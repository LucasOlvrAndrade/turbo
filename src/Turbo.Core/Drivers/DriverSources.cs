using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Storage;

namespace Turbo.Core.Drivers;

public enum SourceKind { Oem, Vendor, Page, OemOnly }

/// <summary>Um lugar oficial de onde o driver de um componente pode ser baixado.</summary>
public sealed record DriverSource(SourceKind Kind, string Provider, string Title, string? Url, bool Direct)
{
    public string? Version { get; init; }
    public DateTime? Date { get; init; }
    public double Mb { get; init; }
    public string? Category { get; init; }
    /// <summary>Verdadeiro quando é mais novo que o instalado; nulo quando não dá para comparar.</summary>
    public bool? Newer { get; init; }
    public bool Older { get; init; }
}

public sealed record PciName(string Vendor, string? Device);
public sealed record LenovoPackage(string Title, string? Version, DateTime? Date, string Category, IReadOnlyList<string> PnpIds, string Url, double Mb);
public sealed record NvidiaProduct(string Psid, string Name, string Pfid);

/// <summary>Resultado da pesquisa: no máximo uma fonte recomendada por componente.</summary>
public sealed record DriverSearch(IReadOnlyDictionary<string, DriverSource> Best, IReadOnlyDictionary<string, PciName> Names, IReadOnlyList<DriverSource> Extras, IReadOnlyList<string> Notes);

/// <summary>
/// Busca de drivers nas fontes dos próprios fabricantes: catálogo do fabricante do PC (Lenovo),
/// serviço de drivers da NVIDIA, páginas oficiais de download e a base pública de IDs PCI.
/// Só consulta e aponta o link oficial; nada é baixado nem instalado aqui.
/// </summary>
public static class DriverSources
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        return c;
    }

    // Só estes domínios podem ser abertos no navegador a partir da tela de drivers.
    private static readonly string[] AllowedHosts =
    [
        "lenovo.com", "nvidia.com", "intel.com", "intel.com.br", "realtek.com", "amd.com", "logitechg.com", "razer.com", "steelseries.com", "corsair.com",
        "dell.com", "hp.com", "asus.com", "gigabyte.com", "msi.com", "asrock.com", "acer.com",
    ];

    public static bool IsAllowed(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0 &&
        AllowedHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    private static async Task<string> Fetch(string url, TimeSpan ttl, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.Root, "cache");
        var file = Path.Combine(dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32] + ".txt");
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < ttl) return await File.ReadAllTextAsync(file, ct);
        }
        catch (IOException) { /* sem cache */ }
        var text = await Http.GetStringAsync(url, ct);
        try
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(file, text, ct);
        }
        catch (IOException) { /* o cache é opcional */ }
        return text;
    }

    private static string? Tag(string xml, string name)
    {
        var m = Regex.Match(xml, $@"<{name}[^>]*>([\s\S]*?)</{name}>");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string Unxml(string? s) =>
        Regex.Replace(s ?? "", @"<!\[CDATA\[([\s\S]*?)\]\]>", "$1").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&amp;", "&").Trim();

    // ---------- base de IDs PCI ----------
    public static Dictionary<string, (string Name, Dictionary<string, string> Devices)> ParsePci(string text)
    {
        var db = new Dictionary<string, (string, Dictionary<string, string>)>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("C ", StringComparison.Ordinal)) break; // seção de classes: fim da lista de fabricantes
            if (line[0] != '\t')
            {
                if (line.Length < 7) continue;
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                db[line[..4]] = (line[6..].Trim(), current);
            }
            else if (line.Length > 7 && line[1] != '\t' && current is not null)
            {
                current[line.Substring(1, 4)] = line[7..].Trim();
            }
        }
        return db;
    }

    public static PciName? LookupPci(Dictionary<string, (string Name, Dictionary<string, string> Devices)>? db, string? deviceId)
    {
        var m = Regex.Match(deviceId ?? "", @"^PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (!m.Success || db is null || !db.TryGetValue(m.Groups[1].Value, out var vendor)) return null;
        var name = Regex.Replace(vendor.Name, @" (Corporation|Co\., Ltd\.|Inc\.|Semiconductor.*|Technology.*)$", "", RegexOptions.IgnoreCase);
        return new PciName(name, vendor.Devices.GetValueOrDefault(m.Groups[2].Value));
    }

    // ---------- catálogo Lenovo ----------
    public static IReadOnlyList<(string Location, string Category)> ParseLenovoCatalog(string xml) =>
        [.. Regex.Matches(xml, @"<package>([\s\S]*?)</package>")
            .Select(m => (Location: Tag(m.Groups[1].Value, "location") ?? "", Category: Unxml(Tag(m.Groups[1].Value, "category"))))
            .Where(e => e.Location.StartsWith("https://download.lenovo.com/", StringComparison.OrdinalIgnoreCase))];

    public static LenovoPackage? ParseLenovoPackage(string xml, string location, string category)
    {
        var installer = Regex.Match(xml, @"<Installer>[\s\S]*?<Name>([^<]+)</Name>");
        if (!installer.Success) return null;
        var head = Regex.Match(xml, @"<Package[^>]*\bversion=""([^""]*)""");
        var title = Regex.Replace(Unxml(Tag(Tag(xml, "Title") ?? "", "Desc")), @"\s*-\s*(10|11)\s*\[64\]\s*$|\s*\[64\]\s*$", "", RegexOptions.IgnoreCase);
        var size = Regex.Match(xml, @"<Installer>[\s\S]*?<Size>(\d+)</Size>");
        var file = Path.GetFileName(installer.Groups[1].Value.Trim());
        return new LenovoPackage(
            title.Length > 0 ? title : file,
            head.Success ? head.Groups[1].Value : null,
            DateTime.TryParse(Tag(xml, "ReleaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            category,
            [.. Regex.Matches(xml, @"<_PnPID>([\s\S]*?)</_PnPID>").Select(m => Unxml(m.Groups[1].Value).ToUpperInvariant()).Where(s => s.Length > 0)],
            location[..(location.LastIndexOf('/') + 1)] + file,
            size.Success ? Math.Round(double.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) / 1048576, 1) : 0);
    }

    private static async Task<(string? Os, List<LenovoPackage> Packages)> Lenovo(string machineType, int build, CancellationToken ct)
    {
        string[] order = build >= 22000 ? ["Win11", "Win10"] : ["Win10", "Win11"];
        foreach (var os in order)
        {
            IReadOnlyList<(string Location, string Category)> entries;
            try { entries = ParseLenovoCatalog(await Fetch($"https://download.lenovo.com/catalog/{machineType}_{os}.xml", Day, ct)); }
            catch (HttpRequestException) { continue; }
            if (entries.Count == 0) continue;

            using var gate = new SemaphoreSlim(6);
            var tasks = entries.Select(async e =>
            {
                await gate.WaitAsync(ct);
                try { return ParseLenovoPackage(await Fetch(e.Location, Day * 7, ct), e.Location, e.Category); }
                catch (HttpRequestException) { return null; }
                finally { gate.Release(); }
            });
            var packages = await Task.WhenAll(tasks);
            return (os, [.. packages.OfType<LenovoPackage>()]);
        }
        return (null, []);
    }

    // ---------- NVIDIA ----------
    public static IReadOnlyList<NvidiaProduct> ParseNvidiaProducts(string xml) =>
        [.. Regex.Matches(xml, @"<LookupValue ParentID=""(\d+)"">\s*<Name>([^<]+)</Name>\s*<Value>(\d+)</Value>")
            .Select(m => new NvidiaProduct(m.Groups[1].Value, Unxml(m.Groups[2].Value).ToLowerInvariant(), m.Groups[3].Value))];

    /// <summary>Acha o produto NVIDIA pelo nome da placa. Notebook e desktop são produtos distintos; prefere o nome exato.</summary>
    public static NvidiaProduct? MatchNvidia(IReadOnlyList<NvidiaProduct> products, string gpuName)
    {
        var want = Regex.Replace(Regex.Replace(gpuName, @"nvidia|\(r\)|\(tm\)", "", RegexOptions.IgnoreCase), @"\s+", " ").Trim().ToLowerInvariant();
        return products.FirstOrDefault(p => p.Name == want)
            ?? products.FirstOrDefault(p => p.Name == Regex.Replace(want, " laptop gpu$", ""))
            ?? products.Where(p => want.Contains(p.Name)).OrderByDescending(p => p.Name.Length).FirstOrDefault();
    }

    private static async Task<DriverSource?> Nvidia(DriverDevice device, int build, CancellationToken ct)
    {
        var products = ParseNvidiaProducts(await Fetch("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3", Day * 7, ct));
        var hit = MatchNvidia(products, device.Name);
        if (hit is null) return null;
        var os = build >= 22000 ? 135 : 57;
        var raw = await Fetch($"https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={hit.Psid}&pfid={hit.Pfid}&osID={os}&languageCode=1046&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1", Day / 4, ct);
        using var doc = JsonDocument.Parse(raw);
        if (!doc.RootElement.TryGetProperty("IDS", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0) return null;
        if (!ids[0].TryGetProperty("downloadInfo", out var info)) return null;
        string? Text(string name) => info.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Uri.UnescapeDataString(v.GetString() ?? "") : null;
        var url = Text("DownloadURL");
        if (string.IsNullOrEmpty(url) || !IsAllowed(url)) return null;
        var version = Text("Version");
        var mine = decimal.TryParse(device.Friendly, NumberStyles.Number, CultureInfo.InvariantCulture, out var a) ? a : (decimal?)null;
        var theirs = decimal.TryParse(version, NumberStyles.Number, CultureInfo.InvariantCulture, out var b) ? b : (decimal?)null;
        return new DriverSource(SourceKind.Vendor, "NVIDIA", Text("Name") is { Length: > 0 } n ? n : "Driver GeForce", url, true)
        {
            Version = version,
            Date = DateTime.TryParse(Text("ReleaseDateTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            Newer = device.State is DriverState.Missing or DriverState.Generic ? true : mine is not null && theirs is not null ? theirs > mine : null,
        };
    }

    // ---------- páginas oficiais por fabricante do chip ----------
    private const string Intel = "https://www.intel.com/content/www/us/en/download/";
    private const string IntelDsa = "https://www.intel.com/content/www/us/en/support/detect.html";

    private sealed record Page(string Maker, string? Class, string? Name, string Title, string Url);

    private static readonly Page[] Pages =
    [
        new("intel", "DISPLAY", @"arc|iris xe|uhd graphics 7\d\d", "Intel Arc & Iris Xe Graphics", Intel + "785597/intel-arc-iris-xe-graphics-windows.html"),
        new("intel", "DISPLAY", @"(u?hd) graphics 6\d\d|iris plus", "Intel 7th–10th Gen Processor Graphics", Intel + "776137/intel-7th-10th-gen-processor-graphics-windows.html"),
        new("intel", "DISPLAY", null, "Intel Driver & Support Assistant", IntelDsa),
        new("intel", "NET", @"wi-?fi|wireless|centrino|\bax\d|\bac \d|\bbe\d", "Intel Wireless Wi-Fi Drivers", Intel + "19351/intel-wireless-wi-fi-drivers-for-windows-10-and-windows-11.html"),
        new("intel", "NET", null, "Intel Ethernet Adapter Complete Driver Pack", Intel + "15084/intel-ethernet-adapter-complete-driver-pack.html"),
        new("intel", "BLUETOOTH", null, "Intel Wireless Bluetooth Drivers", Intel + "18649/intel-wireless-bluetooth-drivers-for-windows-10-and-windows-11.html"),
        new("intel", "MEDIA", "display|tela|sst|smart sound", "Intel Driver & Support Assistant", IntelDsa),
        new("intel", "SYSTEM", null, "Intel Chipset INF Utility", Intel + "19347/chipset-inf-utility.html"),
        new("intel", null, null, "Intel Driver & Support Assistant", IntelDsa),
        new("realtek", "MEDIA", null, "Realtek High Definition Audio Codecs", "https://www.realtek.com/Download/List?cate_id=593"),
        new("realtek", "NET", null, "Realtek PCIe FE / GbE / 2.5G Family Controller", "https://www.realtek.com/Download/List?cate_id=584"),
        new("^amd|advanced micro", "DISPLAY", null, "AMD Software: Adrenalin Edition", "https://www.amd.com/en/support/download/drivers.html"),
        new("^amd|advanced micro", null, null, "AMD Chipset Drivers", "https://www.amd.com/en/support/download/drivers.html"),
        new("lenovo", null, null, "Suporte Lenovo", "https://pcsupport.lenovo.com/"),
        new("nvidia", null, null, "Drivers NVIDIA", "https://www.nvidia.com/pt-br/drivers/"),
        new("logitech", null, null, "Logitech G HUB", "https://www.logitechg.com/pt-br/innovation/g-hub.html"),
        new("razer", null, null, "Razer Synapse", "https://www.razer.com/synapse-4"),
        new("steelseries", null, null, "SteelSeries GG", "https://steelseries.com/gg"),
        new("corsair", null, null, "Corsair iCUE", "https://www.corsair.com/us/en/s/downloads"),
    ];

    // Fabricantes de chip que não publicam drivers: só o fabricante do PC ou da placa distribui.
    private const string OemOnly = "qualcomm|atheros|mediatek|broadcom|asmedia|marvell";

    /// <summary>Página oficial de download para um componente, pelo fabricante do chip.</summary>
    public static DriverSource? PageFor(string maker, string cls, string name)
    {
        if (maker.Length == 0) return null;
        var p = Pages.FirstOrDefault(p => Regex.IsMatch(maker, p.Maker, RegexOptions.IgnoreCase) && (p.Class is null || p.Class == cls) && (p.Name is null || Regex.IsMatch(name, p.Name, RegexOptions.IgnoreCase)));
        return p is null ? null : new DriverSource(SourceKind.Page, maker.Split(' ')[0], p.Title, p.Url, false);
    }

    /// <summary>Compara versões pontilhadas (31.0.101.2111). Devolve nulo quando não dá para comparar.</summary>
    public static int? CompareVersions(string? a, string? b)
    {
        static bool Ok(string? v) => v is not null && Regex.IsMatch(v, @"^\d+(\.\d+){1,3}$");
        if (!Ok(a) || !Ok(b)) return null;
        var x = a!.Split('.').Select(long.Parse).ToArray();
        var y = b!.Split('.').Select(long.Parse).ToArray();
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var (l, r) = (i < x.Length ? x[i] : 0, i < y.Length ? y[i] : 0);
            if (l != r) return l > r ? 1 : -1;
        }
        return 0;
    }

    /// <summary>
    /// Escolhe uma única fonte para o componente: o instalador direto mais novo que o instalado;
    /// se não houver e o componente precisa de atenção, a página oficial. Componente em dia sem versão mais nova fica sem fonte.
    /// </summary>
    public static DriverSource? Pick(DriverDevice device, IReadOnlyList<DriverSource> sources)
    {
        if (device.State == DriverState.Disabled || sources.Count == 0) return null;
        var needs = device.State is DriverState.Missing or DriverState.Generic or DriverState.Old;
        var direct = sources.Where(s => s.Direct && (s.Newer == true || (needs && s.Newer is null)))
            .OrderByDescending(s => s.Newer == true).ThenByDescending(s => s.Kind == SourceKind.Vendor).ThenByDescending(s => s.Date).FirstOrDefault();
        if (direct is not null) return direct;
        if (!needs) return null;
        return sources.FirstOrDefault(s => s.Kind == SourceKind.Page) ?? sources.FirstOrDefault(s => s.Kind == SourceKind.OemOnly);
    }

    /// <summary>Liga os pacotes do catálogo do fabricante do PC aos componentes pelos IDs de hardware.</summary>
    public static void MatchPackages(IReadOnlyList<DriverDevice> devices, IEnumerable<LenovoPackage> packages, Dictionary<string, List<DriverSource>> found, List<DriverSource> extras)
    {
        foreach (var p in packages)
        {
            var source = new DriverSource(SourceKind.Oem, "Lenovo", p.Title, p.Url, true) { Version = p.Version, Date = p.Date, Mb = p.Mb, Category = p.Category };
            var hits = devices.Where(d => p.PnpIds.Any(id => d.Id.Contains(id, StringComparison.OrdinalIgnoreCase) || (d.HardwareId ?? "").Contains(id, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var d in hits)
            {
                var byVersion = CompareVersions(p.Version, d.Version);
                bool? newer = d.State is DriverState.Missing or DriverState.Generic ? true
                    : byVersion is not null ? byVersion > 0
                    : d.Date is not null && p.Date is not null ? p.Date > d.Date.Value.AddDays(30) : null;
                Add(found, d, source with { Newer = newer, Older = newer != true && byVersion < 0 });
            }
            if (hits.Count == 0) extras.Add(source);
        }
    }

    private static void Add(Dictionary<string, List<DriverSource>> found, DriverDevice d, DriverSource s)
    {
        if (!found.TryGetValue(d.Id, out var list)) found[d.Id] = list = [];
        list.Add(s);
    }

    public static async Task<DriverSearch> Search(DriverReport report, int build, CancellationToken ct = default)
    {
        var notes = new List<string>();
        var devices = report.Devices.ToList();
        var found = new Dictionary<string, List<DriverSource>>(StringComparer.OrdinalIgnoreCase);
        var extras = new List<DriverSource>();

        Dictionary<string, (string Name, Dictionary<string, string> Devices)>? pci = null;
        try { pci = ParsePci(await Fetch("https://pci-ids.ucw.cz/v2.2/pci.ids", Day * 30, ct)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { notes.Add("Base de IDs PCI indisponível: dispositivos sem nome ficaram sem identificação."); }
        var names = new Dictionary<string, PciName>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
            if (LookupPci(pci, d.Id) is { } n) names[d.Id] = n;

        // 1. catálogo do fabricante do PC
        var machine = report.Machine;
        if (machine.Maker.Contains("lenovo", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(machine.RawModel, "^[0-9A-Z]{4}", RegexOptions.IgnoreCase))
        {
            try
            {
                var (os, packages) = await Lenovo(machine.RawModel[..4].ToUpperInvariant(), build, ct);
                if (packages.Count == 0) notes.Add("A Lenovo não publica catálogo de drivers para este modelo.");
                else if (os == "Win10" && build >= 22000) notes.Add("A Lenovo só publica drivers de Windows 10 para este modelo; eles costumam funcionar no Windows 11.");
                MatchPackages(devices, packages, found, extras);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { notes.Add("O catálogo da Lenovo não respondeu."); }
        }

        // 2. NVIDIA
        foreach (var d in devices.Where(x => x.Class == "DISPLAY" && $"{x.Maker} {x.Name}".Contains("nvidia", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (await Nvidia(d, build, ct) is { } s) Add(found, d, s);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { notes.Add("O serviço de drivers da NVIDIA não respondeu."); }
        }

        // 3. página oficial do fabricante do chip
        foreach (var d in devices)
        {
            var maker = d.Maker ?? names.GetValueOrDefault(d.Id)?.Vendor ?? "";
            if (found.TryGetValue(d.Id, out var have) && have.Any(s => s.Kind == SourceKind.Vendor)) continue;
            if (PageFor(maker, d.Class, d.Name) is { } page) Add(found, d, page);
            else if (have is null && Regex.IsMatch(maker, OemOnly, RegexOptions.IgnoreCase))
            {
                Add(found, d, new DriverSource(SourceKind.OemOnly, machine.SupportName ?? "fabricante do PC",
                    $"A {maker} não distribui drivers ao público: use o suporte {(machine.SupportName is null ? "do fabricante do PC ou da placa-mãe" : $"da {machine.SupportName}")}.", machine.SupportUrl, false));
            }
        }

        var best = new Dictionary<string, DriverSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
            if (found.TryGetValue(d.Id, out var list) && Pick(d, list) is { } s) best[d.Id] = s;
        return new DriverSearch(best, names, extras, notes);
    }
}

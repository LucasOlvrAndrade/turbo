using System.Management;
using System.Text.RegularExpressions;

namespace Turbo.Core.Drivers;

public enum DriverState { Missing, Generic, Old, Disabled, Ok }

public sealed record RawDriver(string Id, string Name, string Class, string? Provider, string? Version, DateTime? Date, string? HardwareId);
public sealed record RawProblem(string Id, string? Name, string? Class, int Code, string? HardwareId);

public sealed record DriverDevice(string Id, string Name, string Class, string? Provider, string? Maker, string? Version, DateTime? Date, string? HardwareId)
{
    public DriverState State { get; init; } = DriverState.Ok;
    public string? Note { get; init; }
    /// <summary>Explicação do que é o componente, quando o Windows só mostra um nome genérico.</summary>
    public string? What { get; init; }
    public string? Url { get; init; }
    /// <summary>Versão no formato do fabricante (NVIDIA 560.94 em vez de 32.0.15.6094).</summary>
    public string? Friendly { get; init; }
    /// <summary>Idade do driver em meses; nulo quando a data é simbólica ou ausente.</summary>
    public int? Months => Date is { Year: >= 2006 } d ? Math.Max(0, (int)((DateTime.Now - d).TotalDays / 30.44)) : null;
}

public sealed record DriverGroup(string Id, string Name, IReadOnlyList<DriverDevice> Devices);
public sealed record MachineInfo(string Maker, string RawModel, string Model, string Board, string? SupportName, string? SupportUrl);

public sealed record DriverReport(MachineInfo Machine, IReadOnlyList<DriverGroup> Groups)
{
    public IEnumerable<DriverDevice> Devices => Groups.SelectMany(g => g.Devices);
    public int Count(DriverState s) => Devices.Count(d => d.State == s);
}

/// <summary>Inventário de todos os dispositivos físicos e diagnóstico do driver de cada um.</summary>
public static partial class DriverInventory
{
    private static readonly Dictionary<string, string> Vendors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["10DE"] = "NVIDIA", ["1002"] = "AMD", ["1022"] = "AMD", ["8086"] = "Intel", ["8087"] = "Intel", ["10EC"] = "Realtek", ["0BDA"] = "Realtek",
        ["14E4"] = "Broadcom", ["168C"] = "Qualcomm Atheros", ["17CB"] = "Qualcomm", ["1969"] = "Qualcomm Atheros", ["14C3"] = "MediaTek", ["1B21"] = "ASMedia",
        ["144D"] = "Samsung", ["15B7"] = "Western Digital", ["1987"] = "Phison", ["1C5C"] = "SK hynix", ["1E0F"] = "Kioxia", ["1D6A"] = "Marvell (Aquantia)",
        ["046D"] = "Logitech", ["1532"] = "Razer", ["1038"] = "SteelSeries", ["1B1C"] = "Corsair", ["0951"] = "Kingston (HyperX)",
    };

    // Prefixos de ID ACPI registrados por fabricante.
    private static readonly (Regex Prefix, string Vendor)[] AcpiVendors =
    [
        (new("^(INTC?|INTL)"), "Intel"), (new("^AMDI?"), "AMD"), (new("^LEN"), "Lenovo"), (new("^NVDA"), "NVIDIA"), (new("^SYNA?"), "Synaptics"),
        (new("^ELAN"), "ELAN"), (new("^DELL?"), "Dell"), (new("^HPQ|^HPIC"), "HP"), (new("^ASUS?|^ATK"), "ASUS"), (new("^RTK|^RTL"), "Realtek"),
    ];

    private static readonly Dictionary<int, string> Problems = new()
    {
        [1] = "Driver mal configurado", [10] = "O dispositivo não consegue iniciar", [18] = "O driver precisa ser reinstalado", [24] = "Dispositivo ausente ou driver incorreto",
        [28] = "Driver não instalado", [31] = "O Windows não consegue carregar o driver", [37] = "Falha ao inicializar o driver", [39] = "Driver corrompido ou ausente",
        [43] = "O dispositivo parou após relatar um erro", [52] = "Assinatura do driver inválida",
    };

    // Nomes genéricos que o Windows dá a componentes conhecidos quando falta o driver.
    private static readonly (Regex Name, string Class, string What)[] KnownMissing =
    [
        (new("SM Bus|barramento SM", RegexOptions.IgnoreCase), "SYSTEM", "É o SMBus do chipset. Resolve com o pacote de driver de chipset do fabricante."),
        (new("PCI Simple Communications|comunica..o PCI simples", RegexOptions.IgnoreCase), "SYSTEM", "Normalmente é a Intel Management Engine Interface (MEI). Resolve com o driver Intel ME."),
        (new("PCI Memory Controller|Mem.ria PCI", RegexOptions.IgnoreCase), "SYSTEM", "Componente do chipset (controle térmico e de energia). Resolve com o pacote de driver de chipset."),
        (new("PCI Data Acquisition|aquisi..o de dados", RegexOptions.IgnoreCase), "SYSTEM", "Componente do chipset (Intel DPTF ou similar). Resolve com o pacote de chipset."),
        (new("PCI Encryption|criptografia.*PCI", RegexOptions.IgnoreCase), "SYSTEM", "Processador de segurança (AMD PSP). Resolve com o driver de chipset AMD."),
        (new("Network Controller|Controlador de rede", RegexOptions.IgnoreCase), "NET", "Placa Wi-Fi sem driver."),
        (new("Ethernet Controller|Controlador Ethernet", RegexOptions.IgnoreCase), "NET", "Placa de rede cabeada sem driver."),
        (new("Multimedia Audio|Controlador de .udio", RegexOptions.IgnoreCase), "MEDIA", "Placa de som sem driver."),
        (new("Video Controller|Controlador de v.deo", RegexOptions.IgnoreCase), "DISPLAY", "Placa de vídeo sem driver."),
        (new("Universal Serial Bus|USB.*Controller|Controlador.*USB", RegexOptions.IgnoreCase), "USB", "Controlador USB sem driver."),
    ];

    private static readonly (string Id, string Name, string[] Classes)[] Groups =
    [
        ("video", "Placa de vídeo", ["DISPLAY"]), ("chipset", "Chipset e placa-mãe", ["SYSTEM", "PROCESSOR", "FIRMWARE"]), ("audio", "Áudio", ["MEDIA"]),
        ("rede", "Rede e Wi-Fi", ["NET"]), ("bluetooth", "Bluetooth", ["BLUETOOTH"]), ("disco", "Armazenamento", ["HDC", "SCSIADAPTER"]), ("usb", "USB", ["USB"]),
        ("perifericos", "Periféricos e monitor", ["HIDCLASS", "MOUSE", "KEYBOARD", "IMAGE", "CAMERA", "BIOMETRIC", "MONITOR"]), ("outros", "Outros", []),
    ];

    private static readonly HashSet<string> SkipClasses = new(StringComparer.OrdinalIgnoreCase)
        { "SOFTWARECOMPONENT", "SOFTWAREDEVICE", "AUDIOENDPOINT", "VOLUME", "DISKDRIVE", "PRINTQUEUE", "PRINTER", "COMPUTER", "BATTERY", "CDROM", "WPD", "EXTENSION" };

    private static readonly Dictionary<string, string> GpuUrls = new()
    {
        ["NVIDIA"] = "https://www.nvidia.com/pt-br/drivers/", ["AMD"] = "https://www.amd.com/pt/support/download/drivers.html",
        ["Intel"] = "https://www.intel.com.br/content/www/br/pt/download-center/home.html",
    };

    private static readonly (Regex Maker, string Name, string Url)[] Support =
    [
        (new("lenovo", RegexOptions.IgnoreCase), "Lenovo", "https://pcsupport.lenovo.com/"), (new("dell|alienware", RegexOptions.IgnoreCase), "Dell", "https://www.dell.com/support/home/pt-br"),
        (new(@"hewlett|^hp\b", RegexOptions.IgnoreCase), "HP", "https://support.hp.com/br-pt/drivers"), (new("asus", RegexOptions.IgnoreCase), "ASUS", "https://www.asus.com/br/support/download-center/"),
        (new("gigabyte", RegexOptions.IgnoreCase), "Gigabyte", "https://www.gigabyte.com/br/Support"), (new("micro-star|msi", RegexOptions.IgnoreCase), "MSI", "https://br.msi.com/support"),
        (new("asrock", RegexOptions.IgnoreCase), "ASRock", "https://www.asrock.com/support/index.br.asp"), (new("acer", RegexOptions.IgnoreCase), "Acer", "https://www.acer.com/br-pt/support/drivers-and-manuals"),
    ];

    [GeneratedRegex("(?:VEN|VID)_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex PciOrUsbVendor();

    [GeneratedRegex(@"^\*?(?:ACPI\\)?(?:VEN_)?([A-Z]{3,4})[0-9A-F&_]", RegexOptions.IgnoreCase)]
    private static partial Regex AcpiId();

    [GeneratedRegex(@"^(PCI|USB|HDAUDIO|ACPI|DISPLAY|UEFI|INTELAUDIO|BTH|SD|HID)\\", RegexOptions.IgnoreCase)]
    private static partial Regex PhysicalBus();

    /// <summary>Fabricante do chip a partir do ID de hardware (PCI, USB ou ACPI).</summary>
    public static string? HwVendor(string? hardwareId)
    {
        if (string.IsNullOrEmpty(hardwareId)) return null;
        var m = PciOrUsbVendor().Match(hardwareId);
        if (m.Success) return Vendors.GetValueOrDefault(m.Groups[1].Value);
        var a = AcpiId().Match(hardwareId);
        if (!a.Success) return null;
        var code = a.Groups[1].Value.ToUpperInvariant();
        return AcpiVendors.FirstOrDefault(v => v.Prefix.IsMatch(code)).Vendor;
    }

    /// <summary>32.0.15.6094 vira 560.94, o número que a NVIDIA divulga.</summary>
    public static string? NvidiaVersion(string? version)
    {
        var digits = (version ?? "").Replace(".", "");
        if (digits.Length < 5) return null;
        var tail = digits[^5..];
        return $"{int.Parse(tail[..3])}.{tail[3..]}";
    }

    /// <summary>Diagnostica um driver instalado. Devolve nulo para drivers de caixa do Windows que não são um componente a atualizar.</summary>
    public static DriverDevice? Classify(RawDriver d)
    {
        var cls = d.Class.ToUpperInvariant();
        var ms = (d.Provider ?? "").Contains("microsoft", StringComparison.OrdinalIgnoreCase);
        var bus = d.Id.Split('\\')[0].ToUpperInvariant();
        if (SkipClasses.Contains(cls)) return null;
        if (ms && cls is "SYSTEM" or "HIDCLASS" or "MOUSE" or "KEYBOARD" or "PROCESSOR" or "BLUETOOTH" or "FIRMWARE") return null;
        if (ms && bus == "ACPI") return null;
        if (ms && cls == "USB" && !Regex.IsMatch(d.Name, "host controller|controlador de host|controlador host", RegexOptions.IgnoreCase)) return null;
        if (ms && cls == "NET" && bus is not ("PCI" or "USB")) return null;

        var maker = HwVendor(d.HardwareId) ?? HwVendor(d.Id) ?? (ms ? null : d.Provider);
        var device = new DriverDevice(d.Id, d.Name, cls, d.Provider, maker, d.Version, d.Date, d.HardwareId)
        {
            Friendly = cls == "DISPLAY" && maker == "NVIDIA" ? NvidiaVersion(d.Version) : null,
            Url = cls == "DISPLAY" && maker is not null ? GpuUrls.GetValueOrDefault(maker) : null,
        };
        var months = device.Months;
        var generic = ms && (cls == "DISPLAY" || (cls == "MEDIA" && d.Name.Contains("high definition audio", StringComparison.OrdinalIgnoreCase)) || (cls == "NET" && bus == "PCI"));
        if (generic) return device with { State = DriverState.Generic, Note = $"Usando o driver genérico do Windows{(maker is null ? "" : $"; o driver da {maker} libera todos os recursos")}." };
        if (ms) return device with { Note = "Driver padrão do Windows: é o esperado para este componente." };
        if (months >= (cls == "DISPLAY" ? 6 : 36))
            return device with { State = DriverState.Old, Note = cls == "DISPLAY" ? $"Driver de vídeo com {months} meses. Versões novas trazem otimizações para jogos recentes." : $"Driver com {months / 12} anos. Vale conferir se há versão mais nova." };
        if (d.Date is not null && months is null) return device with { Note = "A data deste driver é simbólica (padrão do fabricante), não indica idade." };
        return device;
    }

    /// <summary>Aplica um código de erro do Gerenciador de Dispositivos a um dispositivo.</summary>
    public static DriverDevice WithProblem(DriverDevice d, int code)
    {
        if (code == 22) return d with { State = DriverState.Disabled, Note = "Dispositivo desativado no Gerenciador de Dispositivos (não é falta de driver)." };
        var known = KnownMissing.FirstOrDefault(k => k.Name.IsMatch(d.Name));
        var cls = known.Class ?? (d.Class is "" or "UNKNOWN" && d.Id.StartsWith("PCI", StringComparison.OrdinalIgnoreCase) ? "SYSTEM" : d.Class);
        return d with
        {
            State = DriverState.Missing, Class = cls, What = known.What,
            Note = $"{Problems.GetValueOrDefault(code, "Dispositivo com erro")} (código {code}).{(d.Maker is null ? "" : $" Fabricante do chip: {d.Maker}.")}",
        };
    }

    /// <summary>Monta o relatório a partir das leituras brutas. Separado do WMI para poder ser testado.</summary>
    public static DriverReport Build(IEnumerable<RawDriver> drivers, IEnumerable<RawProblem> problems, MachineInfo machine)
    {
        var pending = problems.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        var devices = new List<DriverDevice>();
        foreach (var raw in drivers)
        {
            pending.Remove(raw.Id, out var problem);
            var device = Classify(raw);
            if (device is null && problem is null) continue;
            device ??= new DriverDevice(raw.Id, raw.Name, raw.Class.ToUpperInvariant(), raw.Provider, HwVendor(raw.HardwareId) ?? HwVendor(raw.Id), raw.Version, raw.Date, raw.HardwareId);
            if (problem is not null) device = WithProblem(device, problem.Code);
            if (seen.Add($"{device.Name}|{device.Version}|{device.State}")) devices.Add(device);
        }
        // Dispositivos com problema que nem têm driver associado: o caso clássico de "driver faltando".
        foreach (var p in pending.Values.Where(p => PhysicalBus().IsMatch(p.Id)))
        {
            var bare = new DriverDevice(p.Id, string.IsNullOrWhiteSpace(p.Name) ? "Dispositivo desconhecido" : p.Name!, (p.Class ?? "").ToUpperInvariant(), null, HwVendor(p.HardwareId) ?? HwVendor(p.Id), null, null, p.HardwareId);
            devices.Add(WithProblem(bare, p.Code));
        }

        var grouped = Groups.Select(g => new DriverGroup(g.Id, g.Name,
            [.. devices.Where(d => g.Classes.Length > 0 ? g.Classes.Contains(d.Class) : !Groups.Any(x => x.Classes.Contains(d.Class)))
                .OrderBy(d => d.State).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]))
            .Where(g => g.Devices.Count > 0).ToList();
        return new DriverReport(machine, grouped);
    }

    public static MachineInfo Machine(string maker, string rawModel, string? family, string board)
    {
        var support = Support.FirstOrDefault(s => s.Maker.IsMatch(maker) || s.Maker.IsMatch(board));
        // A Lenovo guarda o nome comercial em outro campo; o "modelo" é o código da máquina.
        var model = maker.Contains("lenovo", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(family) ? $"{family} ({rawModel})" : rawModel;
        return new MachineInfo(maker, rawModel, model, board, support.Name, support.Url);
    }

    public static DriverReport Read()
    {
        static List<ManagementBaseObject> Query(string wql)
        {
            try { using var s = new ManagementObjectSearcher(wql); return [.. s.Get().Cast<ManagementBaseObject>()]; }
            catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return []; }
        }
        static string S(ManagementBaseObject o, string n) => (o[n] as string ?? "").Trim();
        static DateTime? D(ManagementBaseObject o, string n)
        {
            try { return o[n] is string s && s.Length >= 8 ? ManagementDateTimeConverter.ToDateTime(s) : null; }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        var drivers = Query("SELECT DeviceID, DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, HardWareID FROM Win32_PnPSignedDriver")
            .Where(o => S(o, "DeviceName").Length > 0 && PhysicalBus().IsMatch(S(o, "DeviceID")))
            .Select(o => new RawDriver(S(o, "DeviceID"), S(o, "DeviceName"), S(o, "DeviceClass"), S(o, "DriverProviderName") is { Length: > 0 } p ? p : null,
                S(o, "DriverVersion") is { Length: > 0 } v ? v : null, D(o, "DriverDate"), S(o, "HardWareID") is { Length: > 0 } h ? h : null));
        var problems = Query("SELECT DeviceID, Name, PNPClass, ConfigManagerErrorCode, HardwareID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")
            .Select(o => new RawProblem(S(o, "DeviceID"), S(o, "Name"), S(o, "PNPClass"), Convert.ToInt32(o["ConfigManagerErrorCode"]), (o["HardwareID"] as string[])?.FirstOrDefault()));

        var cs = Query("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var product = Query("SELECT Version FROM Win32_ComputerSystemProduct").FirstOrDefault();
        var board = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var machine = Machine(cs is null ? "" : S(cs, "Manufacturer"), cs is null ? "" : S(cs, "Model"), product is null ? null : S(product, "Version"),
            board is null ? "" : $"{S(board, "Manufacturer")} {S(board, "Product")}".Trim());
        return Build(drivers, problems, machine);
    }
}

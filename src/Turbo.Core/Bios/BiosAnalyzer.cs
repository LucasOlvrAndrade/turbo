using System.Management;
using Microsoft.Win32;
using Turbo.Core.Hardware;

namespace Turbo.Core.Bios;

public enum CheckState { Good, Warn, Bad, Unknown }

/// <summary>O que dá para saber da configuração de firmware de dentro do Windows, sem tocar na BIOS.</summary>
public sealed record BiosFacts(
    string CpuVendor, string Maker, string BoardMaker, string? MemoryType, int MemorySpeed, int RatedSpeed, int Modules,
    bool? Uefi, bool? SecureBoot, bool? Tpm, int? Vbs, bool? Virtualization, string? BiosVersion, DateTime? BiosDate, bool DedicatedGpu);

public sealed record BiosCheck(string Id, string Title, CheckState State, string Value, string Detail);

/// <summary>Um ajuste do passo a passo, com o caminho no menu da BIOS deste fabricante.</summary>
public sealed record BiosStep(string Id, string Title, string Why, string Path, string Level, string? Caution, bool AlreadyOk);

public sealed record BiosGuide(string Vendor, string EntryKey, IReadOnlyList<BiosStep> Steps);

/// <summary>
/// Análise de BIOS e guia passo a passo. O Turbo só lê o estado e orienta:
/// nenhuma configuração de firmware é gravada pelo aplicativo.
/// </summary>
public static partial class BiosAnalyzer
{
    private static readonly (string Key, string Name, string Entry, string[] Match)[] VendorTable =
    [
        ("asus", "ASUS", "Del ou F2", ["asus"]), ("gigabyte", "Gigabyte", "Del", ["gigabyte"]), ("msi", "MSI", "Del", ["micro-star", "msi"]),
        ("asrock", "ASRock", "F2 ou Del", ["asrock"]), ("lenovo", "Lenovo", "F1 (ou Enter e depois F1)", ["lenovo"]), ("dell", "Dell", "F2", ["dell", "alienware"]),
        ("hp", "HP", "F10 (ou Esc e depois F10)", ["hewlett", "hp"]), ("acer", "Acer", "F2 ou Del", ["acer"]),
    ];

    // Caminho de cada ajuste no menu, por fabricante. "generic" vale para quem não está na tabela.
    private static readonly Dictionary<string, Dictionary<string, string>> Paths = new()
    {
        ["xmp"] = new()
        {
            ["asus"] = "Ai Tweaker → Ai Overclock Tuner → XMP (Intel) ou DOCP/EXPO (AMD)",
            ["gigabyte"] = "Tweaker → Extreme Memory Profile (X.M.P.) → Profile 1",
            ["msi"] = "OC → Extreme Memory Profile (XMP) ou A-XMP/EXPO → Enabled",
            ["asrock"] = "OC Tweaker → DRAM Configuration → Load XMP Setting → Profile 1",
            ["oem"] = "Computadores de marca normalmente não têm esta opção: a memória roda na velocidade padrão da placa.",
            ["generic"] = "Procure por XMP, DOCP ou EXPO no menu de overclock ou de memória.",
        },
        ["boost"] = new()
        {
            ["asus"] = "Advanced → CPU Configuration → Intel Turbo Mode / Core Performance Boost → Enabled",
            ["gigabyte"] = "Tweaker → Advanced CPU Settings → Intel Turbo Boost / Core Performance Boost → Enabled",
            ["msi"] = "OC → Advanced CPU Configuration → Intel Turbo Boost / Core Performance Boost → Enabled",
            ["asrock"] = "OC Tweaker → CPU Configuration → Intel Turbo Boost / Core Performance Boost → Enabled",
            ["lenovo"] = "Advanced → CPU Setup → Turbo Mode → Enabled",
            ["dell"] = "Performance → Intel TurboBoost → Enabled",
            ["hp"] = "Advanced → System Options → Turbo-boost → marcado",
            ["generic"] = "Procure por Turbo Boost (Intel) ou Core Performance Boost (AMD) no menu de CPU.",
        },
        ["tpm"] = new()
        {
            ["asus"] = "Advanced → PCH-FW Configuration → PTT (Intel) ou Advanced → AMD fTPM configuration → Firmware TPM",
            ["gigabyte"] = "Settings → Miscellaneous → Intel Platform Trust Technology (PTT) ou AMD CPU fTPM → Enabled",
            ["msi"] = "Settings → Security → Trusted Computing → Security Device Support → Enabled (PTT ou AMD fTPM)",
            ["asrock"] = "Security → Intel Platform Trust Technology ou Advanced → CPU Configuration → AMD fTPM switch",
            ["lenovo"] = "Security → TCG Feature Setup → TCG Security Feature → Active (Firmware TPM)",
            ["dell"] = "Security → TPM 2.0 Security → TPM On",
            ["hp"] = "Security → TPM Embedded Security → TPM Device → Available",
            ["generic"] = "Procure por PTT (Intel), fTPM (AMD) ou Security Device Support no menu de segurança.",
        },
        ["secureboot"] = new()
        {
            ["asus"] = "Boot → Secure Boot → OS Type → Windows UEFI mode",
            ["gigabyte"] = "Boot → Secure Boot → Secure Boot Enable → Enabled",
            ["msi"] = "Settings → Security → Secure Boot → Enabled",
            ["asrock"] = "Security → Secure Boot → Enabled",
            ["lenovo"] = "Security → Secure Boot → Enabled",
            ["dell"] = "Boot Configuration → Secure Boot → Enable Secure Boot",
            ["hp"] = "Security → Secure Boot Configuration → Legacy Support Disable and Secure Boot Enable",
            ["generic"] = "Procure por Secure Boot no menu de Boot ou de Segurança.",
        },
        ["csm"] = new()
        {
            ["asus"] = "Boot → CSM (Compatibility Support Module) → Launch CSM → Disabled",
            ["gigabyte"] = "Boot → CSM Support → Disabled",
            ["msi"] = "Settings → Advanced → Windows OS Configuration → BIOS UEFI/CSM Mode → UEFI",
            ["asrock"] = "Boot → CSM (Compatibility Support Module) → Disabled",
            ["lenovo"] = "Startup → CSM → Disabled, e Boot Mode → UEFI Only",
            ["dell"] = "Boot Configuration → Boot Mode → UEFI (Legacy External Devices desligado)",
            ["hp"] = "Advanced → Secure Boot Configuration → Legacy Support Disable",
            ["generic"] = "Procure por CSM, Legacy Support ou Boot Mode no menu de Boot.",
        },
        ["rebar"] = new()
        {
            ["asus"] = "Advanced → PCI Subsystem Settings → Above 4G Decoding → Enabled, depois Re-Size BAR Support → Enabled",
            ["gigabyte"] = "Settings → IO Ports → Above 4G Decoding → Enabled, depois Re-Size BAR Support → Auto",
            ["msi"] = "Settings → Advanced → PCIe/PCI Sub-system Settings → Above 4G memory → Enabled, depois Re-Size BAR Support → Enabled",
            ["asrock"] = "Advanced → Chipset Configuration → Above 4G Decoding → Enabled, depois C.A.M. (Clever Access Memory) → Enabled",
            ["oem"] = "Computadores de marca raramente expõem esta opção. Se existir, fica no menu de PCI/vídeo.",
            ["generic"] = "Procure por Above 4G Decoding e Resizable BAR no menu de PCI.",
        },
        ["gpu"] = new()
        {
            ["asus"] = "Advanced → System Agent (SA) Configuration → Graphics Configuration → Primary Display → PEG/PCIE",
            ["gigabyte"] = "Settings → IO Ports → Initial Display Output → PCIe 1 Slot",
            ["msi"] = "Settings → Advanced → Integrated Graphics Configuration → Initiate Graphic Adapter → PEG",
            ["asrock"] = "Advanced → Chipset Configuration → Primary Graphics Adapter → PCI Express",
            ["lenovo"] = "Devices → Video Setup → Select Active Video → PEG",
            ["dell"] = "Video → Primary Display → Auto ou a placa dedicada",
            ["generic"] = "Procure por Primary Display ou Initial Display Output no menu de vídeo.",
        },
        ["cstates"] = new()
        {
            ["asus"] = "Advanced → CPU Configuration → CPU Power Management Control → CPU C-states → Disabled (AMD: Global C-state Control)",
            ["gigabyte"] = "Tweaker → Advanced CPU Settings → C-States Control → Disabled (AMD: Global C-state Control)",
            ["msi"] = "OC → CPU Features → Intel C-State → Disabled (AMD: Global C-state Control)",
            ["asrock"] = "Advanced → CPU Configuration → CPU C States Support → Disabled (AMD: Global C-state Control)",
            ["lenovo"] = "Power → Intelligent Cooling / C State Support → C1 ou Disabled",
            ["dell"] = "Performance → C-States Control → desmarcado",
            ["hp"] = "Power → Hardware Power Management → S5 Maximum Power Savings e Runtime Power Management → desmarcados",
            ["generic"] = "Procure por C-States no menu de CPU ou de energia.",
        },
        ["update"] = new() { ["generic"] = "Baixe o arquivo no site de suporte do fabricante, para o modelo exato, e siga o procedimento oficial (Q-Flash, EZ Flash, M-Flash, Instant Flash ou o instalador do fabricante)." },
    };

    private static readonly HashSet<string> Oems = ["lenovo", "dell", "hp", "acer"];

    public static (string Key, string Name, string Entry) Vendor(BiosFacts f)
    {
        var text = $"{f.BoardMaker} {f.Maker}".ToLowerInvariant();
        var hit = VendorTable.FirstOrDefault(v => v.Match.Any(m => text.Split(' ', ',', '.').Contains(m) || (m.Length > 3 && text.Contains(m))));
        return hit.Key is null ? ("generic", "sua placa-mãe", "Del, F2 ou F10") : (hit.Key, hit.Name, hit.Entry);
    }

    private static string PathFor(string step, string vendor)
    {
        var map = Paths[step];
        return map.GetValueOrDefault(vendor) ?? (Oems.Contains(vendor) ? map.GetValueOrDefault("oem") : null) ?? map["generic"];
    }

    /// <summary>Velocidade padrão (JEDEC) mais alta de cada geração: acima disso só com XMP/EXPO.</summary>
    private static int JedecCeiling(string? type) => type switch { "DDR5" => 5600, "DDR4" => 2666, "DDR3" => 1600, _ => 0 };

    public static IReadOnlyList<BiosCheck> Analyze(BiosFacts f)
    {
        var list = new List<BiosCheck>();

        // memória: perfil e canais
        if (f.MemorySpeed <= 0) list.Add(new("xmp", "Perfil de memória (XMP/EXPO)", CheckState.Unknown, "Não identificado", "O Windows não informou a velocidade da memória."));
        else if (f.RatedSpeed > f.MemorySpeed) list.Add(new("xmp", "Perfil de memória (XMP/EXPO)", CheckState.Bad, $"{f.MemorySpeed} MHz", $"O pente suporta {f.RatedSpeed} MHz, mas está rodando a {f.MemorySpeed} MHz. Ative o XMP/EXPO."));
        else if (f.MemorySpeed > JedecCeiling(f.MemoryType)) list.Add(new("xmp", "Perfil de memória (XMP/EXPO)", CheckState.Good, $"{f.MemorySpeed} MHz", "A memória roda acima da velocidade padrão: o perfil está ativo."));
        else list.Add(new("xmp", "Perfil de memória (XMP/EXPO)", CheckState.Warn, $"{f.MemorySpeed} MHz", "A memória roda em uma velocidade padrão. Se a etiqueta do pente indicar mais que isso, o XMP/EXPO está desligado."));

        list.Add(f.Modules switch
        {
            >= 2 => new("dual", "Dual channel", CheckState.Good, $"{f.Modules} pentes", "Dois ou mais pentes instalados."),
            1 => new("dual", "Dual channel", CheckState.Bad, "1 pente", "Um único pente roda em single channel e derruba os FPS mínimos. Dois pentes iguais resolvem."),
            _ => new("dual", "Dual channel", CheckState.Unknown, "Não identificado", "O Windows não listou os pentes de memória."),
        });

        list.Add(f.Uefi switch
        {
            true => new("uefi", "Modo de boot", CheckState.Good, "UEFI", "O Windows inicia em modo UEFI."),
            false => new("uefi", "Modo de boot", CheckState.Warn, "Legacy (CSM)", "O Windows foi instalado em modo antigo. Secure Boot e Resizable BAR só funcionam em UEFI, e mudar exige converter o disco ou reinstalar."),
            null => new("uefi", "Modo de boot", CheckState.Unknown, "Não identificado", "Não foi possível ler o modo de boot."),
        });

        list.Add(f.SecureBoot switch
        {
            true => new("secureboot", "Secure Boot", CheckState.Good, "Ativo", "Exigido pelo Vanguard (Valorant) e por outros anti-cheats."),
            false => new("secureboot", "Secure Boot", CheckState.Warn, "Desligado", "Valorant, Battlefield e Call of Duty recentes exigem Secure Boot ativo."),
            null => new("secureboot", "Secure Boot", f.Uefi == false ? CheckState.Warn : CheckState.Unknown, f.Uefi == false ? "Indisponível" : "Não identificado", f.Uefi == false ? "Não existe em boot Legacy: depende de UEFI." : "Não foi possível ler o estado."),
        });

        list.Add(f.Tpm switch
        {
            true => new("tpm", "TPM 2.0", CheckState.Good, "Presente", "O chip de segurança está ativo e visível para o Windows."),
            false => new("tpm", "TPM 2.0", CheckState.Warn, "Não encontrado", "Sem TPM ativo, o Windows 11 e alguns anti-cheats recusam o PC. Costuma ser só ligar PTT/fTPM na BIOS."),
            null => new("tpm", "TPM 2.0", CheckState.Unknown, "Não identificado", "Não foi possível consultar o TPM."),
        });

        list.Add(f.Vbs switch
        {
            2 => new("vbs", "Segurança baseada em virtualização", CheckState.Warn, "Em execução", "Protege o sistema, mas custa alguns FPS. Desligue em Segurança do Windows → Isolamento de núcleo se priorizar desempenho."),
            0 or 1 => new("vbs", "Segurança baseada em virtualização", CheckState.Good, "Desligada", "Sem custo de desempenho da virtualização."),
            _ => new("vbs", "Segurança baseada em virtualização", CheckState.Unknown, "Não identificado", "Não foi possível consultar o estado."),
        });

        if (f.BiosDate is { } date)
        {
            var years = (int)((DateTime.Now - date).TotalDays / 365.25);
            list.Add(years >= 4
                ? new("update", "Versão da BIOS", CheckState.Warn, $"{f.BiosVersion} · {date:yyyy}", $"BIOS de {years} anos atrás. Versões novas corrigem compatibilidade de memória e falhas de segurança.")
                : new("update", "Versão da BIOS", CheckState.Good, $"{f.BiosVersion} · {date:yyyy}", "BIOS recente."));
        }
        else list.Add(new("update", "Versão da BIOS", CheckState.Unknown, f.BiosVersion ?? "Não identificada", "O Windows não informou a data da BIOS."));

        return list;
    }

    public static BiosGuide Guide(BiosFacts f)
    {
        var (vendor, name, entry) = Vendor(f);
        var checks = Analyze(f).ToDictionary(c => c.Id, c => c.State);
        bool Good(string id) => checks.GetValueOrDefault(id) == CheckState.Good;
        var legacy = f.Uefi == false;
        const string legacyCaution = "Seu Windows está em boot Legacy. Não mude isto agora: o sistema deixa de iniciar. Antes é preciso converter o disco para GPT (mbr2gpt) ou reinstalar em UEFI.";

        var steps = new List<BiosStep>
        {
            new("xmp", "Ativar o perfil de memória (XMP / EXPO / DOCP)", "Faz a memória rodar na velocidade pela qual você pagou. É o ajuste de BIOS que mais aumenta FPS.", PathFor("xmp", vendor), "Recomendado",
                "Se o PC não ligar depois, limpe a CMOS (jumper ou tirar a bateria por 1 minuto) e tudo volta ao padrão.", Good("xmp")),
            new("boost", "Manter Turbo Boost / Core Performance Boost ligado", "Deixa o processador subir a frequência sob carga. Vem ligado de fábrica; confira se ninguém desligou.", PathFor("boost", vendor), "Recomendado", null, false),
            new("tpm", "Ativar o TPM (Intel PTT / AMD fTPM)", "Exigido pelo Windows 11 e por anti-cheats como o Vanguard.", PathFor("tpm", vendor), "Recomendado", null, Good("tpm")),
            new("csm", "Desativar o CSM (boot UEFI puro)", "Pré-requisito para Secure Boot e Resizable BAR.", PathFor("csm", vendor), legacy ? "Avançado" : "Recomendado",
                legacy ? legacyCaution : "Só desative se o Windows já estiver em UEFI (esta análise confirma isso em \"Modo de boot\").", f.Uefi == true && Good("secureboot")),
            new("secureboot", "Ativar o Secure Boot", "Exigido por Valorant, Battlefield e Call of Duty recentes.", PathFor("secureboot", vendor), legacy ? "Avançado" : "Recomendado", legacy ? legacyCaution : null, Good("secureboot")),
        };
        if (f.DedicatedGpu)
        {
            steps.Add(new("rebar", "Ativar Above 4G Decoding e Resizable BAR", "Dá à placa de vídeo acesso direto a toda a VRAM. Ganho em placas RTX 30 / RX 6000 ou mais novas.", PathFor("rebar", vendor), "Opcional",
                legacy ? legacyCaution : "Exige CSM desligado. Em placas mais antigas não tem efeito.", false));
            steps.Add(new("gpu", "Definir a placa dedicada como vídeo primário", "Evita que a BIOS inicialize pelo vídeo integrado.", PathFor("gpu", vendor), "Opcional", "Ligue o monitor na placa de vídeo, não na placa-mãe.", false));
        }
        steps.Add(new("cstates", "Desativar os C-States da CPU", "Reduz a latência de saída dos estados de economia. Ganho pequeno, só para quem busca o mínimo de input lag.", PathFor("cstates", vendor), "Avançado",
            "Aumenta consumo e temperatura em repouso. Não use em notebook.", false));
        steps.Add(new("update", "Atualizar a BIOS", "Melhora compatibilidade de memória e corrige falhas. Só vale o risco se a versão for antiga ou houver um problema a resolver.", PathFor("update", vendor), "Avançado",
            "Nunca desligue o PC durante a atualização: uma queda de energia pode inutilizar a placa-mãe.", Good("update")));

        return new BiosGuide(name, entry, steps);
    }

    /// <summary>Compara a análise atual com a anterior e descreve o que mudou.</summary>
    public static IReadOnlyList<string> Diff(IReadOnlyDictionary<string, string> before, IReadOnlyList<BiosCheck> now) =>
        [.. now.Where(c => before.TryGetValue(c.Id, out var old) && old != c.Value).Select(c => $"{c.Title}: {before[c.Id]} → {c.Value}")];

    public static Dictionary<string, string> Snapshot(IReadOnlyList<BiosCheck> checks) => checks.ToDictionary(c => c.Id, c => c.Value);

    // ---------- leitura ----------
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool GetFirmwareType(out uint firmwareType);

    private static object? Reg(string key, string value)
    {
        try { using var k = Registry.LocalMachine.OpenSubKey(key); return k?.GetValue(value); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    private static List<ManagementBaseObject> Query(string scope, string wql)
    {
        try { using var s = new ManagementObjectSearcher(scope, wql); return [.. s.Get().Cast<ManagementBaseObject>()]; }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return []; }
    }

    public static async Task<BiosFacts> ReadAsync()
    {
        var info = await SystemInfoReader.GetAsync();
        return await Task.Run(() =>
        {
            bool? secure = Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is int s ? s == 1 : null;
            // 1 = BIOS antiga (Legacy/CSM), 2 = UEFI. A chave de Secure Boot só existe em UEFI e serve de segunda fonte.
            bool? uefi = GetFirmwareType(out var type) && type is 1 or 2 ? type == 2 : secure is not null ? true : null;
            var tpmDevices = Query(@"root\cimv2", "SELECT Name FROM Win32_PnPEntity WHERE PNPClass = 'SecurityDevices'");
            bool? tpm = tpmDevices.Any(d => (d["Name"] as string ?? "").Contains("Trusted Platform Module", StringComparison.OrdinalIgnoreCase) || (d["Name"] as string ?? "").Contains("TPM", StringComparison.OrdinalIgnoreCase));
            var guard = Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard").FirstOrDefault();
            int? vbs = guard?["VirtualizationBasedSecurityStatus"] is { } v ? Convert.ToInt32(v) : null;
            var dedicated = info.Gpus.Any(g => g.Name.Contains("nvidia", StringComparison.OrdinalIgnoreCase) || g.Name.Contains("geforce", StringComparison.OrdinalIgnoreCase)
                || g.Name.Contains("radeon rx", StringComparison.OrdinalIgnoreCase) || g.Name.Contains("arc", StringComparison.OrdinalIgnoreCase));
            return new BiosFacts(info.CpuVendor, info.Maker, info.BoardMaker, info.MemoryType, info.MemorySpeed,
                info.Memory.Count == 0 ? 0 : info.Memory.Max(m => m.Speed), info.Memory.Count,
                uefi, secure, tpm, vbs, info.VirtualizationFirmware, info.BiosVersion, info.BiosDate, dedicated);
        });
    }
}

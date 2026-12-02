using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Util;

namespace Turbo.Core.Install;

public sealed record IsoFile(string Path, string Version, long Bytes)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public bool IsWindows11 => Version == "Windows 11";
}

public sealed record UsbDisk(int Number, string Name, long Bytes, string UniqueId, bool IsBoot, bool IsSystem, string Letters);

/// <summary>
/// Grava o pendrive de instalação do Windows a partir de uma ISO.
/// O único disco que este código apaga é o pendrive escolhido, e só depois de reconferir que ele é USB,
/// que não é o disco do sistema e que é o mesmo aparelho que o usuário selecionou.
/// A instalação em si (inclusive em qual disco) é feita pelo instalador do Windows.
/// </summary>
public static class UsbWriter
{
    public const long MinimumBytes = 7_500_000_000;
    private const long Fat32Limit = 32L * 1024 * 1024 * 1024;

    // ---------- ISOs ----------
    public static string VersionOf(string fileName) =>
        Regex.IsMatch(fileName, @"win(dows)?[\s_\-]?11", RegexOptions.IgnoreCase) ? "Windows 11"
        : Regex.IsMatch(fileName, @"win(dows)?[\s_\-]?10", RegexOptions.IgnoreCase) ? "Windows 10" : "Windows";

    /// <summary>Pastas onde o Turbo procura ISOs: a pasta "iso" ao lado do app (ou do projeto) e a pasta Downloads.</summary>
    public static IReadOnlyList<string> IsoFolders()
    {
        var list = new List<string>();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 7 && dir is not null; i++, dir = dir.Parent)
            list.Add(Path.Combine(dir.FullName, "iso"));
        list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        return list;
    }

    public static IReadOnlyList<IsoFile> FindIsos(IEnumerable<string>? folders = null)
    {
        var found = new List<IsoFile>();
        foreach (var folder in folders ?? IsoFolders())
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                // Uma ISO do Windows tem alguns GB: arquivos pequenos são outra coisa ou download incompleto.
                found.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.iso").Where(f => f.Length > 2_000_000_000).Select(f => new IsoFile(f.FullName, VersionOf(f.Name), f.Length)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* pasta inacessível: ignora */ }
        }
        return [.. found.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderByDescending(f => f.Version).ThenBy(f => f.Name)];
    }

    // ---------- pendrives ----------
    public static IReadOnlyList<UsbDisk> ParseDisks(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
            return [.. items.Select(e => new UsbDisk(
                e.GetProperty("Number").GetInt32(), (e.GetProperty("Name").GetString() ?? "Pendrive").Trim(), e.GetProperty("Size").GetInt64(),
                e.GetProperty("Id").GetString() ?? "", e.GetProperty("Boot").GetBoolean(), e.GetProperty("System").GetBoolean(), e.GetProperty("Letters").GetString() ?? ""))];
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return []; }
    }

    public static IReadOnlyList<UsbDisk> ListDisks()
    {
        const string script = "@(Get-Disk | Where-Object { $_.BusType -eq 'USB' } | ForEach-Object { [pscustomobject]@{ Number=[int]$_.Number; Name=[string]$_.FriendlyName; Size=[long]$_.Size; Id=[string]$_.UniqueId; Boot=[bool]$_.IsBoot; System=[bool]$_.IsSystem; " +
            "Letters=(@(Get-Partition -DiskNumber $_.Number -ErrorAction SilentlyContinue | Where-Object { $_.DriveLetter } | ForEach-Object { [string]$_.DriveLetter }) -join ',') } }) | ConvertTo-Json -Compress";
        var r = Shell.PowerShell(script, 60000);
        return r.Ok ? ParseDisks(r.Output) : [];
    }

    /// <summary>Motivo de o pendrive não poder ser usado, ou nulo quando pode.</summary>
    public static string? WhyNot(UsbDisk disk, long isoBytes)
    {
        if (disk.IsBoot || disk.IsSystem) return "Este disco contém o Windows em uso e não pode ser apagado.";
        if (string.IsNullOrEmpty(disk.UniqueId)) return "O Windows não informou a identificação deste disco.";
        if (disk.Bytes < MinimumBytes) return "O pendrive precisa ter pelo menos 8 GB.";
        if (isoBytes > 0 && Math.Min(disk.Bytes, Fat32Limit) < isoBytes + 300_000_000) return "O pendrive é pequeno demais para esta ISO.";
        return null;
    }

    /// <summary>
    /// Script que apaga e formata o pendrive. As conferências rodam de novo aqui dentro, no mesmo instante da gravação:
    /// se o disco daquele número não for mais o pendrive escolhido, o script para antes de tocar em qualquer coisa.
    /// </summary>
    public static string PrepareScript(UsbDisk disk)
    {
        var n = disk.Number;
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$d = Get-Disk -Number {n}");
        sb.AppendLine($"if ($d.BusType -ne 'USB' -or $d.IsBoot -or $d.IsSystem -or [string]$d.UniqueId -ne {Shell.Quote(disk.UniqueId)} -or [long]$d.Size -ne {disk.Bytes}) {{ throw 'O disco {n} mudou ou nao e o pendrive escolhido. Nada foi apagado.' }}");
        sb.AppendLine($"if ($d.IsReadOnly) {{ throw 'O pendrive esta protegido contra gravacao.' }}");
        sb.AppendLine($"if ($d.PartitionStyle -ne 'RAW') {{ Clear-Disk -Number {n} -RemoveData -RemoveOEM -Confirm:$false }}");
        // MBR + FAT32 inicia tanto em UEFI quanto em BIOS antiga.
        sb.AppendLine($"Initialize-Disk -Number {n} -PartitionStyle MBR");
        sb.AppendLine($"if ((Get-Disk -Number {n}).Size -gt 32GB) {{ $p = New-Partition -DiskNumber {n} -Size 30GB -IsActive -AssignDriveLetter }} else {{ $p = New-Partition -DiskNumber {n} -UseMaximumSize -IsActive -AssignDriveLetter }}");
        sb.AppendLine("Format-Volume -Partition $p -FileSystem FAT32 -NewFileSystemLabel 'TURBO' -Confirm:$false | Out-Null");
        sb.AppendLine($"$letter = (Get-Partition -DiskNumber {n} | Where-Object {{ $_.DriveLetter }} | Select-Object -First 1).DriveLetter");
        sb.AppendLine("if (-not $letter) { throw 'O Windows nao atribuiu uma letra ao pendrive.' }");
        sb.AppendLine("Write-Output \"LETTER=$letter\"");
        return sb.ToString();
    }

    private static char? Letter(string output)
    {
        var m = Regex.Match(output, @"LETTER=([A-Za-z])");
        return m.Success ? char.ToUpperInvariant(m.Groups[1].Value[0]) : null;
    }

    private static string Reason(ShellResult r) => (r.Error.Length > 0 ? r.Error : r.Output).Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? $"código {r.Code}";

    /// <summary>Grava o pendrive. Exige administrador. Devolve a letra do pendrive pronto.</summary>
    public static (bool Ok, string? Error, char? Drive) Write(IsoFile iso, UsbDisk disk, InstallOptions options, Action<string> progress)
    {
        if (!File.Exists(iso.Path)) return (false, "A ISO não foi encontrada.", null);
        if (WhyNot(disk, iso.Bytes) is { } why) return (false, why, null);
        string unattend;
        try { unattend = Unattend.Build(options); }
        catch (ArgumentException e) { return (false, e.Message, null); }

        // Reconfere o pendrive agora: ele pode ter sido trocado depois de listado.
        var current = ListDisks().FirstOrDefault(d => d.Number == disk.Number);
        if (current is null || current.UniqueId != disk.UniqueId || current.Bytes != disk.Bytes) return (false, "O pendrive escolhido não está mais conectado. Atualize a lista e escolha de novo.", null);

        var isoQuoted = Shell.Quote(iso.Path);
        progress("Montando a ISO…");
        var mount = Shell.PowerShell($"$ErrorActionPreference='Stop'; $v = Mount-DiskImage -ImagePath {isoQuoted} -PassThru | Get-Volume; Write-Output \"LETTER=$($v.DriveLetter)\"", 120000);
        var source = mount.Ok ? Letter(mount.Output) : null;
        if (source is null) return (false, $"Não foi possível montar a ISO: {Reason(mount)}", null);

        try
        {
            if (!File.Exists($@"{source}:\sources\boot.wim")) return (false, "Esta ISO não parece ser uma mídia de instalação do Windows.", null);

            progress("Apagando e formatando o pendrive…");
            var prepare = Shell.PowerShell(PrepareScript(disk), 600000);
            var target = prepare.Ok ? Letter(prepare.Output) : null;
            if (target is null) return (false, $"Não foi possível preparar o pendrive: {Reason(prepare)}", null);
            if (target == source || target == char.ToUpperInvariant(Environment.SystemDirectory[0])) return (false, "O Windows devolveu uma letra de unidade inesperada. Gravação cancelada.", null);

            // FAT32 não aceita arquivo acima de 4 GB: a imagem de instalação grande é dividida em partes.
            var wim = $@"{source}:\sources\install.wim";
            var split = File.Exists(wim) && new FileInfo(wim).Length >= 4L * 1024 * 1024 * 1024 - 1;

            progress("Copiando os arquivos do Windows…");
            var copy = Shell.Run("robocopy.exe", $@"{source}:\ {target}:\ /E /R:1 /W:1 /NP /NDL /NJH /NJS{(split ? " /XF install.wim" : "")}", 5400000,
                line => { if (line.Trim() is { Length: > 3 } l) progress("Copiando: " + l[(l.LastIndexOf('\\') + 1)..]); });
            if (copy.Code is < 0 or >= 8) return (false, $"A cópia dos arquivos falhou (robocopy {copy.Code}).", target);

            if (split)
            {
                progress("Dividindo a imagem de instalação (alguns minutos)…");
                var dism = Shell.Run("dism.exe", $"/Split-Image /ImageFile:\"{wim}\" /SWMFile:\"{target}:\\sources\\install.swm\" /FileSize:3800", 3600000);
                if (!dism.Ok) return (false, $"Não foi possível dividir a imagem de instalação: {Reason(dism)}", target);
            }

            progress("Gravando o setor de boot…");
            var bootsect = $@"{source}:\boot\bootsect.exe";
            // Só é necessário para iniciar em BIOS antiga; em UEFI o pendrive já inicia sem isto.
            if (File.Exists(bootsect)) Shell.Run(bootsect, $"/nt60 {target}: /mbr", 120000);

            progress("Gravando as respostas automáticas…");
            File.WriteAllText($@"{target}:\autounattend.xml", unattend, new UTF8Encoding(false));
            return (true, null, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (false, e.Message, null);
        }
        finally
        {
            Shell.PowerShell($"Dismount-DiskImage -ImagePath {isoQuoted} | Out-Null", 60000);
        }
    }
}

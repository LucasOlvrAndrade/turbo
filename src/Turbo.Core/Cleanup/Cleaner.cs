using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Turbo.Core.Util;

namespace Turbo.Core.Cleanup;

public sealed record CleanTarget(string Id, string Label, string Hint, IReadOnlyList<string> Dirs, bool RequiresAdmin = false, bool DefaultOn = true, Regex? Match = null, bool RecycleBin = false);

public sealed record CleanScan(CleanTarget Target, long Bytes, int Files);

/// <summary>Limpeza de temporários, caches e lixeira. Só apaga o conteúdo das pastas listadas; a pasta em si fica.</summary>
public static partial class Cleaner
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static IReadOnlyList<CleanTarget> Targets { get; } =
    [
        new("temp", "Arquivos temporários", "Remove arquivos temporários do Windows e dos aplicativos. Os que estiverem em uso são mantidos.", [Path.GetTempPath().TrimEnd('\\')]),
        new("wintemp", "Temporários do Windows", "Conteúdo de Windows\\Temp.", [Path.Combine(Win, "Temp")], RequiresAdmin: true),
        new("prefetch", "Arquivos do Prefetch", "Cache que o Windows usa para acelerar a abertura de programas. É recriado sozinho.", [Path.Combine(Win, "Prefetch")], RequiresAdmin: true, DefaultOn: false),
        new("bin", "Lixeira", "Exclui permanentemente todos os arquivos da Lixeira. Esta ação não pode ser desfeita.", [], DefaultOn: false, RecycleBin: true),
        new("wu", "Cache do Windows Update", "Remove instaladores já utilizados pelo Windows Update. O Windows baixa de novo se precisar.", [Path.Combine(Win, "SoftwareDistribution", "Download")], RequiresAdmin: true),
        new("thumbs", "Cache de miniaturas", "Remove miniaturas do Explorador de Arquivos. Elas são recriadas quando necessário.", [Path.Combine(Local, "Microsoft", "Windows", "Explorer")], DefaultOn: false, Match: ThumbCache()),
        new("crash", "Despejos de falha", "Arquivos .dmp de programas que travaram.", [Path.Combine(Local, "CrashDumps")]),
        new("shaders", "Cache de shaders", "DirectX, NVIDIA e AMD. Os jogos recompilam na próxima abertura; a primeira partida pode engasgar.",
            [Path.Combine(Local, "D3DSCache"), Path.Combine(Local, "NVIDIA", "DXCache"), Path.Combine(Local, "NVIDIA", "GLCache"), Path.Combine(Local, "AMD", "DxCache")], DefaultOn: false),
    ];

    [GeneratedRegex(@"^(thumb|icon)cache_.*\.db$", RegexOptions.IgnoreCase)]
    private static partial Regex ThumbCache();

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShQueryRbInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBin(string? root, ref ShQueryRbInfo info);

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    private static readonly EnumerationOptions Walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true };

    private static IEnumerable<FileInfo> Files(CleanTarget t, string dir)
    {
        // Trava de segurança: nunca varrer uma raiz de unidade nem um caminho curto demais
        // (uma variável TEMP mal configurada apontando para C:\, por exemplo).
        if (dir.Length < 12 || string.Equals(Path.GetPathRoot(dir), dir, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(dir)) return [];
        var info = new DirectoryInfo(dir);
        try
        {
            return t.Match is null ? info.EnumerateFiles("*", Walk) : info.EnumerateFiles("*", Flat).Where(f => t.Match.IsMatch(f.Name));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return []; }
    }

    public static CleanScan Scan(CleanTarget t)
    {
        if (t.RecycleBin)
        {
            var info = new ShQueryRbInfo { Size = Marshal.SizeOf<ShQueryRbInfo>() };
            return SHQueryRecycleBin(null, ref info) == 0 ? new CleanScan(t, info.Bytes, (int)info.Items) : new CleanScan(t, 0, 0);
        }
        long bytes = 0;
        var files = 0;
        foreach (var dir in t.Dirs)
        {
            try
            {
                foreach (var f in Files(t, dir))
                {
                    try { bytes += f.Length; files++; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sumiu ou está bloqueado */ }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* pasta inacessível */ }
        }
        return new CleanScan(t, bytes, files);
    }

    public static IReadOnlyList<CleanScan> ScanAll() => [.. Targets.AsParallel().AsOrdered().Select(Scan)];

    /// <summary>Limpa os alvos pedidos e devolve quantos bytes foram liberados.</summary>
    public static long Clean(IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet();
        long freed = 0;
        foreach (var t in Targets.Where(t => wanted.Contains(t.Id)))
        {
            var before = Scan(t).Bytes;
            if (t.RecycleBin) _ = SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); // sem confirmação, sem progresso, sem som
            else
            {
                foreach (var dir in t.Dirs)
                {
                    foreach (var f in Files(t, dir).ToList())
                    {
                        try { f.Attributes = FileAttributes.Normal; f.Delete(); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso: fica */ }
                    }
                    if (t.Match is null && Directory.Exists(dir))
                    {
                        // Remove as subpastas que ficaram vazias, da mais funda para a mais rasa.
                        foreach (var sub in Directory.EnumerateDirectories(dir, "*", Walk).OrderByDescending(s => s.Length).ToList())
                        {
                            try { Directory.Delete(sub, false); }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* ainda tem arquivo em uso */ }
                        }
                    }
                }
            }
            freed += Math.Max(0, before - Scan(t).Bytes);
        }
        return freed;
    }

    // ----- agendamento pelo Agendador de Tarefas -----
    private const string TaskName = @"Turbo\Limpeza";

    public static bool IsScheduled() => Shell.Run("schtasks.exe", $"/Query /TN \"{TaskName}\"", 15000).Ok;

    /// <param name="frequency">"daily", "weekly" ou "off".</param>
    public static (bool Ok, string? Error) Schedule(string frequency, IEnumerable<string> ids, string exePath)
    {
        if (frequency == "off")
        {
            if (!IsScheduled()) return (true, null);
            var del = Shell.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", 15000);
            return del.Ok ? (true, null) : (false, "O Windows recusou remover a tarefa (exige administrador).");
        }
        var valid = ids.Where(i => Targets.Any(t => t.Id == i && !t.RecycleBin)).ToList();
        if (valid.Count == 0) return (false, "Escolha ao menos um item para a limpeza automática.");
        var when = frequency == "weekly" ? "/SC WEEKLY /D SUN" : "/SC DAILY";
        var r = Shell.Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --clean {string.Join(',', valid)}\" {when} /ST 12:00 /RL HIGHEST /F", 20000);
        return r.Ok ? (true, null) : (false, "O Windows recusou criar a tarefa (exige administrador).");
    }
}

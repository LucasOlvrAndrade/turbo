namespace Turbo.Core.Games;

/// <summary>
/// Acompanha quais jogos conhecidos estão abertos e avisa quando um abre ou fecha.
/// Recebe a lista de executáveis abertos a cada verificação; separado do relógio para poder ser testado.
/// </summary>
public sealed class GameWatch
{
    private readonly HashSet<string> _open = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> Open => _open;

    /// <summary>Jogos que abriram e que fecharam desde a verificação anterior. Na primeira, tudo que está aberto conta como aberto agora.</summary>
    public (IReadOnlyList<string> Started, IReadOnlyList<string> Stopped) Tick(IReadOnlyCollection<string> running)
    {
        var now = new HashSet<string>(running, StringComparer.OrdinalIgnoreCase);
        List<string> started = [.. now.Where(e => !_open.Contains(e))];
        List<string> stopped = [.. _open.Where(e => !now.Contains(e))];
        // Mantém a grafia de quando o jogo foi visto pela primeira vez.
        _open.ExceptWith(stopped);
        _open.UnionWith(started);
        return (started, stopped);
    }
}

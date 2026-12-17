using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Turbo.Core.Games;

namespace Turbo.App.ViewModels;

/// <summary>
/// Vigia os jogos da tela Jogos enquanto o Turbo estiver aberto e avisa quando um abre ou fecha.
/// Só procura (a cada 3 s) quando algum modo automático precisa.
/// </summary>
public sealed class GameMonitor
{
    private GameWatch _watch = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Dictionary<string, string> _games = new(StringComparer.OrdinalIgnoreCase); // exe → nome
    private bool _scanning;

    /// <summary>Diz se algum modo automático está ligado ou esperando um jogo fechar.</summary>
    public Func<bool> Needed { get; set; } = () => false;

    public event Action<string>? Started;
    public event Action<string>? Stopped;

    public GameMonitor()
    {
        _timer.Tick += (_, _) => _ = Scan();
        _timer.Start();
    }

    public int Count => _games.Count;

    /// <summary>Jogos detectados, com ou sem executável conhecido.</summary>
    public IReadOnlyList<Game> Games { get; private set; } = [];

    public void SetGames(IReadOnlyList<Game> games)
    {
        Games = games;
        _games = games.Where(g => g.Exe is not null)
            .GroupBy(g => Path.GetFileName(g.Exe!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
    }

    public string Name(string? exe) => exe is not null && _games.TryGetValue(exe, out var n) ? n : exe ?? "";

    /// <summary>Executáveis de jogos conhecidos abertos agora.</summary>
    public IReadOnlyList<string> Running()
    {
        var names = Process.GetProcesses().Select(p =>
        {
            using (p)
                try { return p.ProcessName + ".exe"; }
                catch (InvalidOperationException) { return ""; } // terminou enquanto lia
        }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. _games.Keys.Where(names.Contains)];
    }

    private async Task Scan()
    {
        if (_scanning || _games.Count == 0) return;
        if (!Needed())
        {
            // Parado, a lista de abertos envelhece: ao voltar, começa do zero (o que estiver aberto conta como recém-aberto).
            if (_watch.Open.Count > 0) _watch = new GameWatch();
            return;
        }
        _scanning = true;
        try
        {
            var running = await Task.Run(Running);
            var (started, stopped) = _watch.Tick(running);
            foreach (var exe in stopped) Stopped?.Invoke(exe);
            foreach (var exe in started) Started?.Invoke(exe);
        }
        finally { _scanning = false; }
    }
}

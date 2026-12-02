using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Games;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class GameViewModel(Game game, JogosViewModel owner) : ObservableObject
{
    public Game Game { get; } = game;
    public string Name => Game.Name;
    public string Source => Game.Source;
    public bool Competitive => Game.Competitive;
    public bool HasExe => Game.Exe is not null;
    public bool NoExe => Game.Exe is null;
    public string ExeLine => Game.Exe is null ? "Executável não identificado: os ajustes por jogo ficam indisponíveis." : System.IO.Path.GetFileName(Game.Exe);
    public string? ExePath => Game.Exe;
    public ImageSource? Icon { get; } = FileIcon.Get(game.Exe);
    public bool HasIcon => Icon is not null;
    public string Initial { get; } = game.Name.Length > 0 ? game.Name[..1].ToUpperInvariant() : "?";

    internal bool Quiet;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AllOn))] private bool _gpu;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AllOn))] private bool _fullscreen;

    public bool AllOn => Gpu && Fullscreen;

    partial void OnGpuChanged(bool value) { if (!Quiet) owner.Toggle(this, GameLibrary.GpuSuffix, value); }
    partial void OnFullscreenChanged(bool value) { if (!Quiet) owner.Toggle(this, GameLibrary.FullscreenSuffix, value); }

    [RelayCommand] private Task ApplyProfile() => owner.ApplyProfile(this);
}

/// <summary>Tela Jogos: jogos detectados e o perfil de cada um.</summary>
public sealed partial class JogosViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly TweakEngine _engine;

    public ObservableCollection<GameViewModel> Games { get; } = [];

    [ObservableProperty] private bool _loading = true;
    [ObservableProperty] private bool _empty;

    public JogosViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Jogos";
        Subtitle = "Perfis prontos para cada jogo instalado";
        Icon = Icons.Gamepad;
    }

    public override Task OnOpenAsync() => Load();

    [RelayCommand]
    private async Task Load()
    {
        Loading = Games.Count == 0;
        var (games, active) = await Task.Run(() =>
        {
            var found = GameLibrary.Detect();
            _engine.Register(found.SelectMany(GameLibrary.Tweaks));
            var on = _engine.GetAllStatus().Where(s => s.Active && s.Tweak.Category == "jogos").Select(s => s.Tweak.Id).ToHashSet();
            return (found, on);
        });
        Games.Clear();
        foreach (var g in games)
        {
            var vm = new GameViewModel(g, this) { Quiet = true };
            vm.Gpu = active.Contains($"jogo-{g.Key}{GameLibrary.GpuSuffix}");
            vm.Fullscreen = active.Contains($"jogo-{g.Key}{GameLibrary.FullscreenSuffix}");
            vm.Quiet = false;
            Games.Add(vm);
        }
        Loading = false;
        Empty = Games.Count == 0;
        Badge = Empty ? null : $"{Games.Count} jogo(s) · {Games.Count(g => g.Gpu || g.Fullscreen)} com perfil";
    }

    private void Set(GameViewModel game, string suffix, bool value)
    {
        game.Quiet = true;
        if (suffix == GameLibrary.GpuSuffix) game.Gpu = value; else game.Fullscreen = value;
        game.Quiet = false;
    }

    internal async void Toggle(GameViewModel game, string suffix, bool enable)
    {
        var id = $"jogo-{game.Game.Key}{suffix}";
        var result = await Task.Run(() => enable ? _engine.Apply(id) : _engine.Revert(id));
        if (!result.Ok)
        {
            Set(game, suffix, !enable); // devolve o interruptor ao estado real
            _ui.Toast(result.Error ?? "Falhou.", true);
            return;
        }
        Badge = $"{Games.Count} jogo(s) · {Games.Count(g => g.Gpu || g.Fullscreen)} com perfil";
    }

    internal async Task ApplyProfile(GameViewModel game)
    {
        if (!game.HasExe) return;
        var enable = !game.AllOn;
        var failed = 0;
        foreach (var suffix in new[] { GameLibrary.GpuSuffix, GameLibrary.FullscreenSuffix })
        {
            var id = $"jogo-{game.Game.Key}{suffix}";
            var result = await Task.Run(() => enable ? _engine.Apply(id) : _engine.Revert(id));
            if (result.Ok) Set(game, suffix, enable); else failed++;
        }
        Badge = $"{Games.Count} jogo(s) · {Games.Count(g => g.Gpu || g.Fullscreen)} com perfil";
        _ui.Toast(failed > 0 ? "Parte do perfil não pôde ser alterada." : enable ? $"Perfil aplicado em {game.Name}. Vale na próxima vez que o jogo abrir." : $"Perfil removido de {game.Name}.", failed > 0);
    }

    [RelayCommand] private void OpenTweaks() => _ui.Navigate("otimizacoes");
    [RelayCommand] private void OpenApps() => _ui.Navigate("essenciais");
}

using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Turbo.App.ViewModels;

/// <summary>O que as telas podem pedir à janela principal: confirmar, avisar, mostrar progresso e navegar.</summary>
public interface IUi
{
    bool IsAdmin { get; }
    Task<bool> Confirm(string title, string text, string ok = "Continuar", bool danger = false);
    void Toast(string message, bool bad = false);
    /// <summary>Mostra um aviso de "trabalhando" até o retorno ser descartado.</summary>
    BusyScope Busy(string title);
    void Navigate(string id);
}

public sealed partial class DialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<bool> _done = new();

    public required string Title { get; init; }
    public string OkLabel { get; init; } = "Continuar";
    public bool Danger { get; init; }
    public bool IsBusy { get; init; }

    [ObservableProperty] private string _text = "";

    public Task<bool> Result => _done.Task;

    [RelayCommand] private void Ok() => _done.TrySetResult(true);
    [RelayCommand] private void Cancel() => _done.TrySetResult(false);
}

public sealed class BusyScope(DialogViewModel dialog, Action close) : IDisposable
{
    public void Set(string text) => dialog.Text = text;
    public void Dispose() => close();
}

public sealed partial class ToastViewModel(string message, bool bad) : ObservableObject
{
    public string Message { get; } = message;
    public bool Bad { get; } = bad;

    /// <summary>Verdadeiro durante o desaparecimento, logo antes de sair da lista.</summary>
    [ObservableProperty] private bool _leaving;
}

public sealed class ToastList : ObservableCollection<ToastViewModel>
{
    public void Show(string message, bool bad)
    {
        var toast = new ToastViewModel(message, bad);
        Add(toast);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(bad ? 7 : 3.5) };
        timer.Tick += (_, _) =>
        {
            if (!toast.Leaving)
            {
                toast.Leaving = true;
                timer.Interval = TimeSpan.FromMilliseconds(150);
                return;
            }
            timer.Stop();
            Remove(toast);
        };
        timer.Start();
    }
}

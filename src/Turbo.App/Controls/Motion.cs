using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Turbo.App.Controls;

/// <summary>
/// Escala de movimento do app. Clique: 100–160 ms. Hover, menu e troca de tela: 150–200 ms. Diálogo: 200 ms. Nada de interface passa de 300 ms; só o anel do Painel (600 ms), que anima apenas quando o valor muda.
/// Só opacidade e transformação são animadas. Entrada sempre desacelerando (ease-out).
/// </summary>
public static class Motion
{
    /// <summary>Falso quando o Windows está com "Efeitos de animação" desligado (Acessibilidade).</summary>
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    public static readonly IEasingFunction Out = Freeze(new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 });

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>Faz o elemento surgir subindo alguns pixels. Usado na troca de tela.</summary>
    public static void Reveal(FrameworkElement element, double fromY = 6, int ms = 180)
    {
        if (!Enabled)
        {
            element.Opacity = 1;
            element.RenderTransform = Transform.Identity;
            return;
        }
        var shift = new TranslateTransform(0, fromY);
        element.RenderTransform = shift;
        var duration = TimeSpan.FromMilliseconds(ms);
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, duration) { EasingFunction = Out });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms * 0.7)) { EasingFunction = Out });
    }
}

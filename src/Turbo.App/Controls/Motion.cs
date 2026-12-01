using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Turbo.App.Controls;

/// <summary>
/// Escala de movimento do app. Micro: 150–200 ms. Revelação: 350–450 ms. Cena do painel: 900 ms.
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
    public static void Reveal(FrameworkElement element, double fromY = 20, int ms = 420)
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

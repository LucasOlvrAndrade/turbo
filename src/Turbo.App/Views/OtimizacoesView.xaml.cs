using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Turbo.App.Controls;

namespace Turbo.App.Views;

public partial class OtimizacoesView : UserControl
{
    public OtimizacoesView() => InitializeComponent();

    // O menu surge em 150 ms a partir do botão; aberto pelo teclado, aparece direto.
    private void OnMoreOpened(object sender, EventArgs e)
    {
        if (!Motion.Enabled || MoreButton.IsKeyboardFocused || MoreMenu.RenderTransform is not ScaleTransform scale) return;
        var duration = TimeSpan.FromMilliseconds(150);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = Motion.Out });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = Motion.Out });
        MoreMenu.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
    }
}
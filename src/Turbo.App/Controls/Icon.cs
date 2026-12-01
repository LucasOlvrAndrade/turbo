using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Turbo.App.Controls;

/// <summary>Desenha um ícone de <see cref="Icons"/> na cor do texto. O modelo visual fica em Themes/Theme.xaml.</summary>
public class Icon : Control
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon));

    public static readonly DependencyProperty FilledProperty =
        DependencyProperty.Register(nameof(Filled), typeof(bool), typeof(Icon));

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Preenche a forma em vez de só contornar (estrela, play, aviso).</summary>
    public bool Filled
    {
        get => (bool)GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }
}

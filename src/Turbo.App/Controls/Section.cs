using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Turbo.App.Controls;

/// <summary>Título de seção com ícone e linha. O modelo visual fica em Themes/Theme.xaml.</summary>
public class Section : Control
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Section));
    public static readonly DependencyProperty IconDataProperty = DependencyProperty.Register(nameof(IconData), typeof(Geometry), typeof(Section));

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public Geometry? IconData { get => (Geometry?)GetValue(IconDataProperty); set => SetValue(IconDataProperty, value); }
}

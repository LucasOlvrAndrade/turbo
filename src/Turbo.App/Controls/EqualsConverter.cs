using System.Globalization;
using System.Windows.Data;

namespace Turbo.App.Controls;

/// <summary>Verdadeiro quando o valor é igual ao parâmetro. Marca o segmento selecionado.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public static readonly EqualsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value?.ToString(), parameter?.ToString());

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

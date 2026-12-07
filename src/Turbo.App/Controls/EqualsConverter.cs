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

/// <summary>Verdadeiro quando os dois valores ligados são o mesmo objeto (item de uma lista e o item escolhido).</summary>
public sealed class SameConverter : IMultiValueConverter
{
    public static readonly SameConverter Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) => values.Length == 2 && Equals(values[0], values[1]);

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

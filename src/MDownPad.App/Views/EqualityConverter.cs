using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace MDownPad.App.Views;

/// <summary>
/// Binds a radio-style check state to one value of a property: checked when the value equals the converter parameter;
/// checking it sets the property to the parameter, unchecking leaves the property alone (another choice was checked).
/// </summary>
public sealed class EqualityConverter : IValueConverter
{
    public static EqualityConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : BindingOperations.DoNothing;
}

using System.Globalization;
using TabBoard.ViewModels;

namespace TabBoard.Views;

/// <summary>True when the value is a non-empty string (or any non-null object).</summary>
public sealed class NotEmptyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s ? s.Length > 0 : value is not null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when the number is greater than zero.</summary>
public sealed class PositiveConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i ? i > 0 : value is double d && d > 0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Logical NOT.</summary>
public sealed class InvertConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>A tile's fill: the parameter colour when the count is above zero, the plain surface otherwise.</summary>
public sealed class CountFillConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int and > 0 ? parameter as Color ?? Palette.Surface : Palette.Surface;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// A count's colour: the parameter colour (or plain text) when above zero, faint at zero, so the
/// numbers that matter are the ones that light up.
/// </summary>
public sealed class CountColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int and > 0 ? parameter as Color ?? Palette.Text : Palette.Faint;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

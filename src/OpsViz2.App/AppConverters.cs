using System.Globalization;
using Avalonia.Data.Converters;

namespace OpsViz2;

/// <summary>
/// Конвертеры текста для таблиц и подписей: формат задается здесь, а не
/// StringFormat в XAML (там ломаются фигурные скобки и пробелы).
/// </summary>
public sealed class MassTextConverter : IValueConverter
{
    public static readonly MassTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double mass ? Fmt.Mass(mass) : "—";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NumberTextConverter : IValueConverter
{
    public static readonly NumberTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double number ? Fmt.Number(number) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DeltaTextConverter : IValueConverter
{
    public static readonly DeltaTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double delta) return "";
        return (delta >= 0 ? "+" : "") + Fmt.Number(delta) + " т";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PercentTextConverter : IValueConverter
{
    public static readonly PercentTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double pct ? Fmt.Pct(pct) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ShortDateTextConverter : IValueConverter
{
    public static readonly ShortDateTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime date ? date.ToString("dd.MM.yy HH:mm", CultureInfo.CurrentCulture) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class TimeTextConverter : IValueConverter
{
    public static readonly TimeTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime date ? date.ToString("HH:mm", CultureInfo.CurrentCulture) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>DatePicker в Avalonia работает с DateTimeOffset?, модель — с DateTime?.</summary>
public sealed class DateOffsetConverter : IValueConverter
{
    public static readonly DateOffsetConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime date ? new DateTimeOffset(date) : (DateTimeOffset?)null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTimeOffset offset ? (DateTime?)offset.Date : (DateTime?)null;
}

using Avalonia.Data.Converters;
using Avalonia.Media;
using System.Globalization;

namespace OpsViz2;

/// <summary>Палитра продуктов и цветов отметок: стабильный цвет по тексту.</summary>
public static class Palette
{
    private static readonly Color[] ProductColors =
    {
        Color.Parse("#E5484D"), Color.Parse("#2F7FD0"), Color.Parse("#3FA45B"), Color.Parse("#8E4EC6"),
        Color.Parse("#F76B15"), Color.Parse("#AD5700"), Color.Parse("#D6409F"), Color.Parse("#12A594"),
        Color.Parse("#F5A524"), Color.Parse("#7C9BD6"), Color.Parse("#E78AC3"), Color.Parse("#A6D854"),
        Color.Parse("#C9A227"), Color.Parse("#22B8CF"), Color.Parse("#B37FEB"), Color.Parse("#8A94A6")
    };

    private static readonly Dictionary<string, IBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IBrush ForProduct(string? product)
    {
        var key = string.IsNullOrWhiteSpace(product) ? "—" : product.Trim();
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var hash = 0;
            foreach (var ch in key) hash = unchecked(hash * 397) ^ ch;
            var color = ProductColors[(hash & 0x7FFFFFFF) % ProductColors.Length];
            var brush = new SolidColorBrush(color);
            Cache[key] = brush;
            return brush;
        }
    }

    /// <summary>Цвета отметок (как выбор цвета в Excel): 0 — жёлтый, 1 — зелёный, ...</summary>
    public static readonly (string Name, Color Color)[] Marks =
    {
        ("Жёлтый", Color.Parse("#FFF3B0")),
        ("Зелёный", Color.Parse("#C8F7C5")),
        ("Голубой", Color.Parse("#C9E8FF")),
        ("Розовый", Color.Parse("#FFD6E7")),
        ("Оранжевый", Color.Parse("#FFE0C2")),
        ("Сиреневый", Color.Parse("#E4D6FF"))
    };

    public static readonly (string Name, Color Color)[] MarkForegrounds =
    {
        ("Жёлтый", Color.Parse("#8A6D00")),
        ("Зелёный", Color.Parse("#1B7A2A")),
        ("Голубой", Color.Parse("#0B5C8A")),
        ("Розовый", Color.Parse("#9B2C62")),
        ("Оранжевый", Color.Parse("#A34A00")),
        ("Сиреневый", Color.Parse("#5B3CA8"))
    };
}

public sealed class MarkBrushConverter : IValueConverter
{
    public static readonly MarkBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var mark = value is int i ? i : -1;
        if (mark < 0 || mark >= Palette.Marks.Length) return Brushes.Transparent;
        return new SolidColorBrush(Palette.Marks[mark].Color);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MarkTextConverter : IValueConverter
{
    public static readonly MarkTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var mark = value is int i ? i : -1;
        return mark < 0 ? "" : "●";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MarkForegroundConverter : IValueConverter
{
    public static readonly MarkForegroundConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var mark = value is int i ? i : -1;
        if (mark < 0 || mark >= Palette.MarkForegrounds.Length) return Brushes.Transparent;
        return new SolidColorBrush(Palette.MarkForegrounds[mark].Color);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class TrimmedTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString() ?? "";
        var limit = parameter is string s && int.TryParse(s, out var n) ? n : 60;
        return text.Length <= limit ? text : text[..limit] + "…";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

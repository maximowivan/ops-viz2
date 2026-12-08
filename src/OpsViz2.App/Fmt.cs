using System.Globalization;

namespace OpsViz2;

/// <summary>Форматирование чисел и масс как в привычной Excel-таблице (ru-RU).</summary>
public static class Fmt
{
    private static readonly CultureInfo Ru = new("ru-RU");

    public static string Mass(double value)
    {
        var abs = Math.Abs(value);
        if (abs >= 1000) return value.ToString("#,0", Ru) + " т";
        if (abs >= 10) return value.ToString("#,0.#", Ru) + " т";
        return value.ToString("#,0.###", Ru) + " т";
    }

    public static string MassOrDash(double? value) => value.HasValue ? Mass(value.Value) : "—";

    public static string Number(double? value) => value?.ToString("#,0.###", Ru) ?? "";

    public static string Pct(double? value) => value.HasValue ? value.Value.ToString("#,0.#", Ru) + "%" : "";

    public static string Date(DateTime? value) => value?.ToString("dd.MM.yy HH:mm", Ru) ?? "";

    public static string Time(DateTime? value) => value?.ToString("HH:mm", Ru) ?? "";
}

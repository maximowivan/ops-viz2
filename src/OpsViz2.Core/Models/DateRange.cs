namespace OpsViz2.Core.Models;

/// <summary>Период выгрузки/фильтра (операционные сутки начинаются в 12:00).</summary>
public readonly record struct DateRange(DateTime From, DateTime To)
{
    public override string ToString() =>
        From.ToString("dd.MM.yy HH:mm") + " — " + To.ToString("dd.MM.yy HH:mm");
}

public static class OperationalDay
{
    /// <summary>Текущие операционные сутки: 12:00:01 — +1 сутки (по времени машины).</summary>
    public static DateRange Current(DateTime now)
    {
        var start = now.Hour >= 12
            ? now.Date.AddHours(12).AddSeconds(1)
            : now.Date.AddDays(-1).AddHours(12).AddSeconds(1);
        return new DateRange(start, start.AddDays(1));
    }

    /// <summary>Сдвиг периода на days суток (как кнопки «предыдущие/следующие сутки» в Excel).</summary>
    public static DateRange Shift(DateRange range, int days) =>
        new(range.From.AddDays(days), range.To.AddDays(days));

    /// <summary>Период из дат и времени «с/по»; дата без времени даёт начало суток.</summary>
    public static DateRange FromParts(DateTime from, TimeSpan fromTime, DateTime to, TimeSpan toTime) =>
        new(from.Date + fromTime, to.Date + toTime);

    /// <summary>
    /// Верхняя граница «следующих суток» как в Excel: не позже завтрашних 12:00:01,
    /// чтобы не уйти в будущее.
    /// </summary>
    public static DateRange ClampToNow(DateRange range, DateTime now)
    {
        var limit = now.Date.AddDays(1).AddHours(12).AddSeconds(1);
        return range.To <= limit ? range : new DateRange(range.From, limit);
    }
}

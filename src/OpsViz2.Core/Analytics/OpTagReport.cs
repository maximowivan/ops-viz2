using OpsViz2.Core.Models;

namespace OpsViz2.Core.Analytics;

/// <summary>
/// Строка отчёта по отмеченной операции: сторона (источник/приёмник), её тег,
/// начало/конец операции, масса операции и (после чтения PI) значения тега
/// на начало и конец. Назначение — разбор заявки: почему расходятся массы
/// «источник/приёмник» или почему в операции нули/нет данных.
/// </summary>
public sealed class OpTagRow
{
    public required Operation Operation { get; init; }
    /// <summary>"источник" или "приёмник".</summary>
    public required string Side { get; init; }
    public string Tag { get; init; } = "";
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    /// <summary>Масса стороны в операции (SourceMass или ReceiverMass).</summary>
    public double? OperationMass { get; init; }
    /// <summary>Признак проблемной операции: нет массы / нулевая масса / расхождение; пусто — норма.</summary>
    public string Issue { get; init; } = "";

    public double? ValueStart { get; set; }
    public double? ValueEnd { get; set; }
    public bool StartRead { get; set; }
    public bool EndRead { get; set; }

    public bool HasTag => !string.IsNullOrWhiteSpace(Tag);
    public double? TagDelta => ValueStart.HasValue && ValueEnd.HasValue ? ValueEnd.Value - ValueStart.Value : (double?)null;
    public double? MassMinusDelta => OperationMass.HasValue && TagDelta.HasValue ? OperationMass.Value - TagDelta.Value : (double?)null;
}

public static class OpTagReport
{
    public const double DefaultIssueThresholdPct = 5.0;

    /// <summary>Короткий признак, почему операция попала в разбор (для заявок по разбалансу и нулям).</summary>
    public static string IssueFor(Operation op, double thresholdPct = DefaultIssueThresholdPct)
    {
        if (op.SourceMass is null || op.ReceiverMass is null) return "нет массы";
        if (op.SourceMass.Value <= 0 || op.ReceiverMass.Value <= 0) return "нулевая масса";
        if (op.DeltaPct is { } pct && pct > thresholdPct) return $"расхождение {pct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}%";
        return "";
    }

    /// <summary>По две строки на каждую отмеченную операцию: тег источника и тег приёмника.</summary>
    public static List<OpTagRow> Build(IEnumerable<Operation> marked, DateTime processedAt, double thresholdPct = DefaultIssueThresholdPct)
    {
        var rows = new List<OpTagRow>();
        foreach (var op in marked)
        {
            var end = op.End ?? processedAt;
            var issue = IssueFor(op, thresholdPct);
            rows.Add(new OpTagRow
            {
                Operation = op,
                Side = "источник",
                Tag = op.SourceTag?.Trim() ?? "",
                Start = op.Start,
                End = end,
                OperationMass = op.SourceMass,
                Issue = issue
            });
            rows.Add(new OpTagRow
            {
                Operation = op,
                Side = "приёмник",
                Tag = op.ReceiverTag?.Trim() ?? "",
                Start = op.Start,
                End = end,
                OperationMass = op.ReceiverMass,
                Issue = issue
            });
        }
        return rows;
    }

    /// <summary>Уникальные пары (тег, момент), которые нужно прочитать из PI для отчёта.</summary>
    public static List<(string Tag, DateTime Moment)> RequiredReads(IEnumerable<OpTagRow> rows)
    {
        var set = new HashSet<(string Tag, DateTime Moment)>();
        foreach (var row in rows)
        {
            if (!row.HasTag) continue;
            set.Add((row.Tag, row.Start));
            set.Add((row.Tag, row.End));
        }
        return set.ToList();
    }
}

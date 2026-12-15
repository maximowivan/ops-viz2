namespace OpsViz2.Core.Pi;

/// <summary>Выборка серий значений тегов за период равномерными точками (для своего тренда).</summary>
public static class PiTrend
{
    public static List<PiSeries> Collect(
        IPiPointReader reader,
        IEnumerable<string> tags,
        DateTime from,
        DateTime to,
        int pointsPerTag = 96,
        int maxTags = 12,
        Action<int, int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var unique = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxTags)
            .ToList();

        if (to <= from) to = from.AddHours(1);
        if (pointsPerTag < 2) pointsPerTag = 2;

        var result = new List<PiSeries>();
        for (var index = 0; index < unique.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tag = unique[index];
            var series = new PiSeries { Tag = tag };
            try
            {
                for (var i = 0; i < pointsPerTag; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var t = from + TimeSpan.FromTicks((long)((to - from).Ticks * (i / (double)(pointsPerTag - 1))));
                    var value = reader.ReadValueAt(tag, t);
                    series.Points.Add(new PiPointValue { Time = t, Value = value });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                series.Error = ex.GetBaseException().Message;
            }
            result.Add(series);
            progress?.Invoke(index + 1, unique.Count);
        }
        return result;
    }
}

using OpsViz2.Core.Models;

namespace OpsViz2.Core.Analytics;

/// <summary>Один тег цепочки и моменты времени, на которые нужны значения (PI DataLink).</summary>
public sealed class TagSample
{
    public required string Tag { get; init; }
    public required IReadOnlyList<DateTime> Times { get; init; }
    /// <summary>Цепочка тегов, по которой тег найден (для листа «Теги2» это одна операция).</summary>
    public IReadOnlyList<string> Chain { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Замена макросов «Теги» и «Теги2»: по отмеченным операциям собирает теги
/// и моменты времени (начало/конец операции; для незакрытых — время формирования),
/// затем рекурсивно раскрывает связи тегов через остальные операции
/// (findrecursive из VBA), чтобы получить полный набор точек для выгрузки
/// значений из PI (DataLink/PI SDK — вне приложения).
/// </summary>
public static class TagCollector
{
    public static List<TagSample> Collect(
        IEnumerable<Operation> marked,
        IEnumerable<Operation> all,
        DateTime processedAt,
        DateTime? periodStart = null,
        DateTime? periodEnd = null)
    {
        var ops = all as IReadOnlyList<Operation> ?? all.ToList();
        var seed = new List<(string Tag, DateTime Start, DateTime End)>();
        foreach (var op in marked)
        {
            var end = op.End ?? processedAt;
            if (!string.IsNullOrWhiteSpace(op.SourceTag))
                seed.Add((op.SourceTag!.Trim(), NormalizeStart(op.Start), NormalizeEnd(end)));
            if (!string.IsNullOrWhiteSpace(op.ReceiverTag))
                seed.Add((op.ReceiverTag!.Trim(), NormalizeStart(op.Start), NormalizeEnd(end)));
        }

        var samples = new Dictionary<string, (HashSet<DateTime> Times, List<string> Chain)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (tag, _, _) in seed)
        {
            if (!samples.ContainsKey(tag))
                samples[tag] = (new HashSet<DateTime>(), new List<string> { tag });
        }

        foreach (var (tag, start, end) in seed)
        {
            var entry = samples[tag];
            entry.Times.Add(start);
            entry.Times.Add(end);
        }

        // Связи тегов через операции: тег источника ↔ тег приемника.
        var links = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var times = new Dictionary<string, HashSet<DateTime>>(StringComparer.OrdinalIgnoreCase);
        void AddTime(string tag, DateTime time)
        {
            if (!times.TryGetValue(tag, out var set)) times[tag] = set = new HashSet<DateTime>();
            set.Add(time);
        }
        void AddLink(string a, string b)
        {
            if (!links.TryGetValue(a, out var set)) links[a] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(b);
            if (!links.TryGetValue(b, out var back)) links[b] = back = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            back.Add(a);
        }

        foreach (var op in ops)
        {
            var start = op.Start > DateTime.MinValue ? NormalizeStart(op.Start) : DateTime.MinValue;
            var end = NormalizeEnd(op.End ?? processedAt);
            var s = TrimTag(op.SourceTag);
            var d = TrimTag(op.ReceiverTag);
            if (s is not null)
            {
                if (start > DateTime.MinValue) AddTime(s, start);
                AddTime(s, end);
            }
            if (d is not null)
            {
                if (start > DateTime.MinValue) AddTime(d, start);
                AddTime(d, end);
            }
            if (s is not null && d is not null) AddLink(s, d);
        }

        // Волна от исходных тегов по связям.
        var queue = new Queue<string>(samples.Keys);
        var visited = new HashSet<string>(samples.Keys, StringComparer.OrdinalIgnoreCase);
        while (queue.Count > 0)
        {
            var tag = queue.Dequeue();
            var sample = samples[tag];
            if (times.TryGetValue(tag, out var opTimes))
                foreach (var t in opTimes) sample.Times.Add(t);

            if (!links.TryGetValue(tag, out var neighbours)) continue;
            foreach (var next in neighbours)
            {
                if (visited.Add(next)) queue.Enqueue(next);
                if (!samples.ContainsKey(next))
                    samples[next] = (new HashSet<DateTime>(), sample.Chain.Append(next).ToList());
            }
        }

        return samples
            .OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .Select(s => new TagSample
            {
                Tag = s.Key,
                Times = s.Value.Times
                    .Where(t => periodStart is null || t >= periodStart)
                    .Where(t => periodEnd is null || t <= periodEnd)
                    .OrderBy(t => t)
                    .ToList(),
                Chain = s.Value.Chain
            })
            .ToList();
    }

    private static string? TrimTag(string? tag) => string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();

    // Смены на предприятии начинаются в 08:00: границы смен в выгрузке
    // приходят как 08:01 / 07:59:59 — приводим к одному моменту (как VBA findrecursive).
    private static DateTime NormalizeStart(DateTime value) =>
        value.TimeOfDay == new TimeSpan(8, 1, 0) ? value.Date.AddHours(8).AddSeconds(1) : value;

    private static DateTime NormalizeEnd(DateTime value) =>
        value.TimeOfDay == new TimeSpan(7, 59, 59) ? value.Date.AddHours(8) : value;
}

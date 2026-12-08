using System.Text;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Graph;
using OpsViz2.Core.Import;
using OpsViz2.Core.Models;

namespace OpsViz2;

/// <summary>
/// Проверка без окна: загрузить выгрузку, построить схему, посчитать расхождения
/// и теги, записать отчет в файл. Запуск: OpsViz2.exe --selftest &lt;файл&gt; [отчет].
/// </summary>
internal static class SelfTest
{
    public static int Run(string path, string? reportPath)
    {
        var report = new StringBuilder();
        var code = 0;
        try
        {
            report.AppendLine($"Файл: {path}");
            var operations = ExcelOperationsReader.Read(path);
            report.AppendLine($"Операций: {operations.Count}");
            report.AppendLine($"Период данных: {operations.Min(o => o.Start):dd.MM.yy HH:mm} — " +
                              $"{operations.Max(o => o.End ?? o.Start):dd.MM.yy HH:mm}");
            report.AppendLine($"С ручным вводом: {operations.Count(o => o.ManualSourceMass > 0 || o.ManualReceiverMass > 0)}");
            report.AppendLine($"Без времени начала: {operations.Count(o => o.Start == DateTime.MinValue)}");
            report.AppendLine($"Без массы: {operations.Count(o => !o.SourceMass.HasValue || !o.ReceiverMass.HasValue)}");
            foreach (var broken in operations.Where(o => o.Start == DateTime.MinValue).Take(3))
                report.AppendLine($"  странная строка: {broken.SourceName} -> {broken.ReceiverName}");

            var perOperation = FlowGraph.Build(operations, new GraphOptions());
            var diverged = perOperation.MarkDivergence(5);
            report.AppendLine($"Граф по операциям: узлов {perOperation.Nodes.Count}, связей {perOperation.Edges.Count}, " +
                              $"возвратных {perOperation.Edges.Count(e => e.IsBack)}");
            report.AppendLine($"Расхождений >5%: {diverged}");
            report.AppendLine($"Границы схемы: {perOperation.Bounds.Width:0}x{perOperation.Bounds.Height:0}");

            var grouped = FlowGraph.Build(operations, new GraphOptions { GroupParallel = true });
            grouped.MarkDivergence(5);
            report.AppendLine($"Группировка операций: связей {grouped.Edges.Count}");

            var marked = operations.Take(20).ToList();
            foreach (var op in marked) op.Mark = 0;
            var tags = TagCollector.Collect(marked, operations, DateTime.Now);
            report.AppendLine($"Теги по 20 отмеченным операциям: {tags.Count}, точек: {tags.Sum(t => t.Times.Count)}");

            var layoutMs = 0L;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 10; i++) FlowGraph.Build(operations, new GraphOptions());
            layoutMs = watch.ElapsedMilliseconds / 10;
            report.AppendLine($"Раскладка: ~{layoutMs} мс на схему");
            report.AppendLine("РЕЗУЛЬТАТ: OK");
        }
        catch (Exception ex)
        {
            report.AppendLine("РЕЗУЛЬТАТ: ОШИБКА");
            report.AppendLine(ex.ToString());
            code = 1;
        }

        var target = reportPath
                     ?? Path.Combine(Path.GetTempPath(), "opsviz2-selftest.txt");
        try
        {
            File.WriteAllText(target, report.ToString(), new UTF8Encoding(true));
        }
        catch
        {
            // Если отчет не записался — код возврата все равно расскажет о результате.
        }

        return code;
    }
}

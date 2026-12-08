using OpsViz2.Core.Models;

namespace OpsViz2.Core.Graph;

public partial class FlowGraph
{
    /// <summary>
    /// Пересчет расхождений под текущий допуск: помечает операции и считает
    /// для каждого узла, сколько его операций выходит за порог. Возвращает
    /// общее число операций с расхождением.
    /// </summary>
    public int MarkDivergence(double thresholdPct)
    {
        var count = 0;
        foreach (var operation in Edges.SelectMany(e => e.Ops))
        {
            operation.Diverged = operation.DeltaPct is { } pct && pct > thresholdPct;
            if (operation.Diverged) count++;
        }

        foreach (var node in Nodes)
        {
            var diverged = 0;
            foreach (var edge in node.In) diverged += edge.Ops.Count(o => o.Diverged);
            foreach (var edge in node.Out) diverged += edge.Ops.Count(o => o.Diverged);
            node.DivergedOps = diverged;
        }

        return count;
    }
}

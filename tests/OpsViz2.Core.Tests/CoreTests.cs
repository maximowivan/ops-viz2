using OpsViz2.Core.Analytics;
using OpsViz2.Core.Export;
using OpsViz2.Core.Graph;
using OpsViz2.Core.Import;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Tests;

public class PeriodTests
{
    [Fact]
    public void Current_day_before_noon_uses_yesterday()
    {
        var range = OperationalDay.Current(new DateTime(2026, 12, 7, 9, 30, 0));
        Assert.Equal(new DateTime(2026, 12, 6, 12, 0, 1), range.From);
        Assert.Equal(new DateTime(2026, 12, 7, 12, 0, 1), range.To);
    }

    [Fact]
    public void Current_day_after_noon_starts_today()
    {
        var range = OperationalDay.Current(new DateTime(2026, 12, 7, 15, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 7, 12, 0, 1), range.From);
        Assert.Equal(new DateTime(2026, 12, 8, 12, 0, 1), range.To);
    }

    [Fact]
    public void Shift_moves_both_bounds()
    {
        var range = OperationalDay.Shift(new DateRange(new DateTime(2026, 12, 7, 12, 0, 1), new DateTime(2026, 12, 8, 12, 0, 1)), -1);
        Assert.Equal(new DateTime(2026, 12, 6, 12, 0, 1), range.From);
        Assert.Equal(new DateTime(2026, 12, 7, 12, 0, 1), range.To);
    }
}

public class GraphTests
{
    private static Operation Op(string src, string dst, double? srcMass, double? dstMass, DateTime? start = null,
        string? product = "Бензин") => new()
    {
        SourceName = src,
        ReceiverName = dst,
        Start = start ?? new DateTime(2026, 9, 30, 12, 1, 0),
        End = start?.AddHours(1) ?? new DateTime(2026, 9, 30, 13, 0, 0),
        SourceMass = srcMass,
        ReceiverMass = dstMass,
        SourceProduct = product,
        ReceiverProduct = product,
        SourceTag = src + "-tag",
        ReceiverTag = dst + "-tag"
    };

    [Fact]
    public void Build_keeps_edges_and_marks_back_edges()
    {
        var ops = new List<Operation>
        {
            Op("A", "B", 10, 10),
            Op("B", "C", 8, 8),
            Op("C", "A", 2, 2)
        };

        var graph = FlowGraph.Build(ops, new GraphOptions());

        Assert.Equal(3, graph.Nodes.Count);
        Assert.Equal(3, graph.Edges.Count);
        Assert.Contains(graph.Edges, e => e.IsBack);
        Assert.All(graph.Nodes, n => Assert.True(n.X >= 0 && n.Y >= 0 && n.W > 0 && n.H > 0));
        Assert.True(graph.Bounds.Width > 0 && graph.Bounds.Height > 0);
        Assert.All(graph.Edges, e => Assert.True(e.Samples.Length >= 2));
    }

    [Fact]
    public void Group_parallel_merges_edges_and_sums_mass()
    {
        var ops = new List<Operation>
        {
            Op("A", "B", 10, 10),
            Op("A", "B", 15, 15),
            Op("B", "C", 5, 5)
        };

        var graph = FlowGraph.Build(ops, new GraphOptions { GroupParallel = true });

        Assert.Equal(2, graph.Edges.Count);
        var edge = graph.Edges.Single(e => e.Src.Name == "A" && e.Dst.Name == "B");
        Assert.Equal(2, edge.Count);
        Assert.Equal(25, edge.Mass);
        Assert.Equal(25, graph.Nodes.Single(n => n.Name == "A").OutMass);
    }

    [Fact]
    public void Filters_by_period_and_hidden_nodes()
    {
        var ops = new List<Operation>
        {
            Op("A", "B", 10, 10, new DateTime(2026, 9, 30, 12, 0, 0)),
            Op("B", "C", 5, 5, new DateTime(2026, 10, 1, 12, 0, 0))
        };

        var graph = FlowGraph.Build(ops, new GraphOptions
        {
            DateFrom = new DateTime(2026, 9, 30, 0, 0, 0),
            DateTo = new DateTime(2026, 9, 30, 23, 59, 0)
        });
        Assert.Single(graph.Edges);

        var hidden = FlowGraph.Build(ops, new GraphOptions
        {
            Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "B" }
        });
        Assert.Empty(graph.HiddenNodes());
        Assert.Empty(hidden.Edges);
    }

    [Fact]
    public void Divergence_marks_operations_above_threshold()
    {
        var ops = new List<Operation>
        {
            Op("A", "B", 100, 105), // 4.76 %
            Op("B", "C", 100, 130)  // 23 %
        };
        var graph = FlowGraph.Build(ops, new GraphOptions());

        var count = graph.MarkDivergence(5);
        Assert.Equal(1, count);
        Assert.False(ops[0].Diverged);
        Assert.True(ops[1].Diverged);
        Assert.Equal(0, graph.Nodes.Single(n => n.Name == "A").DivergedOps);
        Assert.Equal(1, graph.Nodes.Single(n => n.Name == "C").DivergedOps);
    }

    [Fact]
    public void Chain_edges_walks_whole_path()
    {
        var graph = FlowGraph.Build(new List<Operation>
        {
            Op("A", "B", 10, 10), Op("B", "C", 8, 8), Op("D", "E", 1, 1)
        }, new GraphOptions());

        var node = graph.Nodes.Single(n => n.Name == "B");
        var chain = graph.ChainEdges(node, downstream: true, upstream: true);
        Assert.Equal(2, chain.Count);
    }
}

public static class GraphTestExtensions
{
    /// <summary>Узлы, не попавшие ни в одно ребро (для проверки фильтра скрытых).</summary>
    public static IEnumerable<FlowNode> HiddenNodes(this FlowGraph graph) =>
        graph.Nodes.Where(n => n.In.Count == 0 && n.Out.Count == 0);
}

public class TagCollectorTests
{
    [Fact]
    public void Collect_expands_tag_chain_through_operations()
    {
        var ops = new List<Operation>
        {
            new()
            {
                SourceName = "A", ReceiverName = "B",
                Start = new DateTime(2026, 9, 30, 12, 1, 0), End = new DateTime(2026, 9, 30, 16, 0, 0),
                SourceTag = "T1", ReceiverTag = "T2", SourceMass = 1, ReceiverMass = 1
            },
            new()
            {
                SourceName = "B", ReceiverName = "C",
                Start = new DateTime(2026, 9, 30, 16, 0, 0), End = null,
                SourceTag = "T2", ReceiverTag = "T3", SourceMass = 1, ReceiverMass = 1
            }
        };
        var marked = new[] { ops[0] };
        var processedAt = new DateTime(2026, 9, 30, 18, 0, 0);

        var samples = TagCollector.Collect(marked, ops, processedAt);

        Assert.Contains(samples, s => s.Tag == "T1");
        Assert.Contains(samples, s => s.Tag == "T2");
        var t3 = samples.Single(s => s.Tag == "T3");
        Assert.Contains(new DateTime(2026, 9, 30, 16, 0, 0), t3.Times);
        Assert.Contains(new DateTime(2026, 9, 30, 18, 0, 0), t3.Times); // незакрытая операция → время формирования
    }
}

public class CsvTests
{
    [Fact]
    public void Operations_roundtrip_keeps_values()
    {
        var ops = new List<Operation>
        {
            new()
            {
                SourceName = "Цех 1;Резервуар \"А\"", ReceiverName = "Цех 2",
                Start = new DateTime(2026, 9, 30, 12, 1, 0), End = new DateTime(2026, 9, 30, 16, 0, 0),
                SourceProduct = "Бензин", ReceiverProduct = "Бензин",
                SourceMass = 100.5, ReceiverMass = 101.25,
                Uid = "{11111111-1111-1111-1111-111111111111}",
                SourceTag = "TAG:1", ReceiverTag = "TAG:2"
            }
        };

        var path = Path.Combine(Path.GetTempPath(), "opsviz2-test-" + Guid.NewGuid() + ".csv");
        try
        {
            OperationsCsv.Write(path, ops);
            var loaded = OperationsCsv.Read(path);
            Assert.Single(loaded);
            Assert.Equal(ops[0].SourceName, loaded[0].SourceName);
            Assert.Equal(100.5, loaded[0].SourceMass);
            Assert.Equal(101.25, loaded[0].ReceiverMass);
            Assert.Equal(new DateTime(2026, 9, 30, 16, 0, 0), loaded[0].End);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}

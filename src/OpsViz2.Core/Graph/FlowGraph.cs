using OpsViz2.Core.Models;

namespace OpsViz2.Core.Graph;

public sealed class GraphOptions
{
    /// <summary>Склеить параллельные операции одной пары объектов в одну связь.</summary>
    public bool GroupParallel;
    public string? ProductFilter;
    public IReadOnlySet<string>? Hidden;
    public DateTime? DateFrom;
    public DateTime? DateTo;
    public double MinMass;
}

public sealed class FlowNode
{
    public required string Name { get; init; }
    public double InMass { get; internal set; }
    public double OutMass { get; internal set; }
    public int Layer { get; internal set; }
    public int Order { get; internal set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; internal set; }
    public double H { get; internal set; }
    public List<FlowEdge> In { get; } = new();
    public List<FlowEdge> Out { get; } = new();

    /// <summary>Сколько операций узла имеют расхождение выше допуска (ставит аналитика).</summary>
    public int DivergedOps { get; internal set; }

    public bool IsSource => In.Count == 0 && Out.Count > 0;
    public bool IsSink => Out.Count == 0 && In.Count > 0;
    public double Throughput => Math.Max(InMass, OutMass);

    public override string ToString() => Name;
}

public sealed class FlowEdge
{
    public required FlowNode Src { get; init; }
    public required FlowNode Dst { get; init; }
    public double Mass { get; internal set; }
    public int Count { get; internal set; }
    public string MainProduct { get; internal set; } = "";
    public Dictionary<string, double> Products { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Operation> Ops { get; } = new();
    public bool IsBack { get; internal set; }
    public double Thickness { get; internal set; }
    public GraphPoint[] Samples { get; internal set; } = Array.Empty<GraphPoint>();
    public double LabelX { get; internal set; }
    public double LabelY { get; internal set; }

    internal double SrcPortY;
    internal double DstPortY;

    public override string ToString() => Src.Name + " -> " + Dst.Name;
}

/// <summary>Точка в координатах схемы (без зависимости от UI-фреймворка).</summary>
public readonly record struct GraphPoint(double X, double Y);

public readonly record struct GraphRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IntersectsWith(GraphRect other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
}

/// <summary>
/// Граф потоков массы: узлы — объекты, рёбра — перекачки. Раскладка слоями
/// (longest path по DAG) с уменьшением пересечений барицентром, как в OpsViz v1,
/// но без зависимостей от WPF.
/// </summary>
public sealed partial class FlowGraph
{
    public const double NodeW = 175;
    private const double HGap = 245;
    private const double VGap = 26;
    private const double TopPad = 30;
    private const double LeftPad = 30;

    public List<FlowNode> Nodes { get; } = new();
    public List<FlowEdge> Edges { get; } = new();
    public GraphRect Bounds { get; private set; } = new(0, 0, 200, 200);
    public double MaxEdgeMass { get; private set; } = 1;

    private double _maxNodeThroughput = 1;

    public static FlowGraph Build(IEnumerable<Operation> operations, GraphOptions options)
    {
        var graph = new FlowGraph();
        var nodeMap = new Dictionary<string, FlowNode>(StringComparer.OrdinalIgnoreCase);
        FlowNode Node(string name)
        {
            if (!nodeMap.TryGetValue(name, out var node))
            {
                node = new FlowNode { Name = name };
                nodeMap[name] = node;
                graph.Nodes.Add(node);
            }
            return node;
        }

        var kept = operations.Where(o =>
            !string.IsNullOrWhiteSpace(o.SourceName) &&
            !string.IsNullOrWhiteSpace(o.ReceiverName) &&
            !o.SourceName.Equals(o.ReceiverName, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(options.ProductFilter))
            kept = kept.Where(o => Eq(o.SourceProduct, options.ProductFilter) || Eq(o.ReceiverProduct, options.ProductFilter));
        if (options.MinMass > 0)
            kept = kept.Where(o => (o.SourceMass ?? 0) >= options.MinMass || (o.ReceiverMass ?? 0) >= options.MinMass);
        if (options.Hidden is { Count: > 0 })
            kept = kept.Where(o => !options.Hidden.Contains(o.SourceName) && !options.Hidden.Contains(o.ReceiverName));
        if (options.DateFrom is { } from)
            kept = kept.Where(o => o.Start > DateTime.MinValue && o.Start >= from);
        if (options.DateTo is { } to)
            kept = kept.Where(o => o.Start > DateTime.MinValue && o.Start <= to && (o.End is null || o.End <= to));

        var list = kept.ToList();

        if (!options.GroupParallel)
        {
            foreach (var op in list)
            {
                var edge = new FlowEdge { Src = Node(op.SourceName), Dst = Node(op.ReceiverName) };
                AddOperation(edge, op);
                graph.Edges.Add(edge);
            }
        }
        else
        {
            foreach (var group in list.GroupBy(o => o.SourceName + "\u0001" + o.ReceiverName, StringComparer.OrdinalIgnoreCase))
            {
                var edge = new FlowEdge { Src = Node(group.First().SourceName), Dst = Node(group.First().ReceiverName) };
                foreach (var op in group) AddOperation(edge, op);
                graph.Edges.Add(edge);
            }
        }

        foreach (var edge in graph.Edges)
        {
            edge.Src.Out.Add(edge);
            edge.Dst.In.Add(edge);
            edge.Src.OutMass += edge.Mass;
            edge.Dst.InMass += edge.Mass;
            edge.MainProduct = edge.Products.OrderByDescending(p => p.Value)
                .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Key).FirstOrDefault() ?? "";
        }

        graph.Nodes.RemoveAll(n => n.In.Count == 0 && n.Out.Count == 0);
        graph.MaxEdgeMass = graph.Edges.Count > 0 ? Math.Max(1, graph.Edges.Max(e => e.Mass)) : 1;
        graph.Layout();
        return graph;
    }

    private static void AddOperation(FlowEdge edge, Operation op)
    {
        var mass = Math.Max(op.SourceMass ?? 0, op.ReceiverMass ?? 0);
        edge.Mass += mass;
        edge.Count++;
        edge.Ops.Add(op);
        var product = string.IsNullOrWhiteSpace(op.SourceProduct)
            ? (string.IsNullOrWhiteSpace(op.ReceiverProduct) ? "—" : op.ReceiverProduct!)
            : op.SourceProduct!;
        edge.Products[product] = edge.Products.TryGetValue(product, out var m) ? m + mass : mass;
    }

    private static bool Eq(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    // ---------- раскладка ----------

    private void Layout()
    {
        if (Nodes.Count == 0)
        {
            Bounds = new GraphRect(0, 0, 200, 200);
            return;
        }

        MarkBackEdges();

        var layer = Nodes.ToDictionary(n => n, _ => 0);
        var changed = true;
        var guard = 0;
        while (changed && guard++ < Nodes.Count + 2)
        {
            changed = false;
            foreach (var edge in Edges)
            {
                if (edge.IsBack) continue;
                var next = layer[edge.Src] + 1;
                if (next > layer[edge.Dst])
                {
                    layer[edge.Dst] = next;
                    changed = true;
                }
            }
        }
        foreach (var node in Nodes) node.Layer = layer[node];

        var layers = Nodes.GroupBy(n => n.Layer).OrderBy(g => g.Key)
            .Select(g => g.OrderByDescending(n => n.Throughput).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList())
            .ToList();

        for (var pass = 0; pass < 6; pass++)
        {
            for (var i = 1; i < layers.Count; i++)
                OrderByBarycenter(layers[i], n => n.In.Where(e => !e.IsBack).Select(e => e.Src), layers[i - 1]);
            for (var i = layers.Count - 2; i >= 0; i--)
                OrderByBarycenter(layers[i], n => n.Out.Where(e => !e.IsBack).Select(e => e.Dst), layers[i + 1]);
        }

        _maxNodeThroughput = Math.Max(1, Nodes.Max(n => n.Throughput));
        var columnHeights = layers
            .Select(col => col.Sum(NodeHeight) + VGap * Math.Max(0, col.Count - 1))
            .ToList();
        var maxColumnHeight = columnHeights.Count > 0 ? columnHeights.Max() : 0;

        for (var i = 0; i < layers.Count; i++)
        {
            var y = TopPad + (maxColumnHeight - columnHeights[i]) / 2;
            var order = 0;
            foreach (var node in layers[i])
            {
                node.W = NodeW;
                node.H = NodeHeight(node);
                node.X = LeftPad + i * (NodeW + HGap);
                node.Y = y;
                node.Order = order++;
                y += node.H + VGap;
            }
        }

        Reroute();
    }

    private double NodeHeight(FlowNode node)
    {
        var ports = Math.Max(node.In.Count, node.Out.Count);
        var byPorts = 26.0 * (ports + 1);
        var byMass = 24 + 56 * Math.Sqrt(node.Throughput / _maxNodeThroughput);
        var h = Math.Max(Math.Max(byMass, byPorts), 24);
        return Math.Min(h, 1500);
    }

    private static void OrderByBarycenter(List<FlowNode> column, Func<FlowNode, IEnumerable<FlowNode>> neighbors, List<FlowNode> reference)
    {
        var index = new Dictionary<FlowNode, int>();
        for (var i = 0; i < reference.Count; i++) index[reference[i]] = i;

        var keyed = column.Select((node, i) =>
        {
            var ns = neighbors(node).Where(index.ContainsKey).Select(x => index[x]).ToList();
            return (Node: node, Key: ns.Count == 0 ? (double)i : ns.Average(), Index: i);
        }).OrderBy(a => a.Key).ThenBy(a => a.Index).ToList();

        column.Clear();
        foreach (var item in keyed) column.Add(item.Node);
    }

    private sealed class DfsFrame
    {
        public required FlowNode Node;
        public int Index;
    }

    /// <summary>
    /// Возвратные рёбра: обход в глубину явным стеком (длинные цепочки объектов
    /// на предприятии не должны переполнять стек), ребро в «серый» узел — возвратное.
    /// </summary>
    private void MarkBackEdges()
    {
        var state = Nodes.ToDictionary(n => n, _ => 0);
        var stack = new Stack<DfsFrame>();
        foreach (var root in Nodes)
        {
            if (state[root] != 0) continue;
            state[root] = 1;
            stack.Push(new DfsFrame { Node = root, Index = 0 });
            while (stack.Count > 0)
            {
                var frame = stack.Peek();
                var outs = frame.Node.Out;
                if (frame.Index >= outs.Count)
                {
                    state[frame.Node] = 2;
                    stack.Pop();
                    continue;
                }
                var edge = outs[frame.Index++];
                var s = state[edge.Dst];
                if (s == 1) edge.IsBack = true;
                else if (s == 0)
                {
                    state[edge.Dst] = 1;
                    stack.Push(new DfsFrame { Node = edge.Dst, Index = 0 });
                }
            }
        }
    }

    // ---------- маршруты рёбер ----------

    public void Reroute()
    {
        if (Nodes.Count == 0)
        {
            Bounds = new GraphRect(0, 0, 200, 200);
            return;
        }

        foreach (var edge in Edges)
            edge.Thickness = Clamp(1.5 + 14 * Math.Sqrt(edge.Mass / MaxEdgeMass), 1.5, 16);

        foreach (var node in Nodes)
        {
            var outs = node.Out.OrderBy(e => e.Dst.Y + e.Dst.H / 2).ThenBy(e => e.Dst.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var ins = node.In.OrderBy(e => e.Src.Y + e.Src.H / 2).ThenBy(e => e.Src.Name, StringComparer.OrdinalIgnoreCase).ToList();
            for (var i = 0; i < outs.Count; i++) outs[i].SrcPortY = node.Y + node.H * (i + 1) / (outs.Count + 1);
            for (var i = 0; i < ins.Count; i++) ins[i].DstPortY = node.Y + node.H * (i + 1) / (ins.Count + 1);
        }

        var lane = 0;
        var bottom = Nodes.Max(n => n.Y + n.H);
        foreach (var edge in Edges)
        {
            if (!edge.IsBack)
            {
                var p0 = new GraphPoint(edge.Src.X + edge.Src.W, edge.SrcPortY);
                var p3 = new GraphPoint(edge.Dst.X, edge.DstPortY);
                var k = Math.Max(80, (p3.X - p0.X) * 0.6);
                edge.Samples = SampleBezier(p0, new GraphPoint(p0.X + k, p0.Y), new GraphPoint(p3.X - k, p3.Y), p3, 32);
            }
            else
            {
                var laneY = bottom + 40 + lane * 26;
                lane++;
                var p0 = new GraphPoint(edge.Src.X + edge.Src.W / 2, edge.Src.Y + edge.Src.H);
                var p3 = new GraphPoint(edge.Dst.X + edge.Dst.W / 2, edge.Dst.Y + edge.Dst.H);
                edge.Samples = SampleBezier(p0, new GraphPoint(p0.X, laneY), new GraphPoint(p3.X, laneY), p3, 40);
            }

            var mid = edge.Samples[edge.Samples.Length / 2];
            edge.LabelX = mid.X;
            edge.LabelY = mid.Y;
        }

        var b2 = Nodes.Max(n => n.Y + n.H);
        Bounds = new GraphRect(0, 0, Nodes.Max(n => n.X + n.W) + LeftPad, b2 + TopPad + 60 + lane * 26);
    }

    public static GraphPoint[] SampleBezier(GraphPoint p0, GraphPoint p1, GraphPoint p2, GraphPoint p3, int segments)
    {
        var points = new GraphPoint[segments + 1];
        for (var i = 0; i <= segments; i++)
        {
            var t = i / (double)segments;
            var u = 1 - t;
            points[i] = new GraphPoint(
                u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X,
                u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y);
        }
        return points;
    }

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;

    // ---------- трассировка цепочек ----------

    /// <summary>Все рёбра, достижимые от узла вверх и/или вниз (подсветка «весь путь»).</summary>
    public HashSet<FlowEdge> ChainEdges(FlowNode start, bool downstream, bool upstream)
    {
        var set = new HashSet<FlowEdge>();
        if (downstream) Walk(start, n => n.Out, set);
        if (upstream) Walk(start, n => n.In, set);
        return set;
    }

    private static void Walk(FlowNode start, Func<FlowNode, List<FlowEdge>> next, HashSet<FlowEdge> set)
    {
        var queue = new Queue<FlowNode>();
        queue.Enqueue(start);
        var seen = new HashSet<FlowNode> { start };
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            foreach (var edge in next(node))
            {
                if (!set.Add(edge)) continue;
                var other = edge.Src == node ? edge.Dst : edge.Src;
                if (seen.Add(other)) queue.Enqueue(other);
            }
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using System.Globalization;
using Avalonia.Input;
using Avalonia.Media;
using OpsViz2.Core.Graph;
using OpsViz2.Core.Models;

namespace OpsViz2.Controls;

/// <summary>
/// Схема потоков: своя отрисовка (не WPF-канвас) — линии-Безье, подписи масс,
/// узлы с приходом/расходом, подсветка цепочек, поиск, зум/пан, перетаскивание.
/// </summary>
public sealed class GraphView : Control
{
    private FlowGraph? _graph;
    private FlowNode? _selectedNode;
    private FlowEdge? _selectedEdge;
    private double _scale = 1;
    private double _offsetX;
    private double _offsetY;    private bool _needsFit = true;

    private FlowNode? _dragNode;
    private Point _dragStart;
    private double _dragOriginX, _dragOriginY;
    private bool _panning;
    private Point _panStart;
    private Point _downPoint;
    private bool _downOnBackground;

    private readonly HashSet<FlowNode> _searchMatches = new();
    private readonly List<FlowNode> _searchOrder = new();
    private int _searchIndex = -1;

    private readonly Dictionary<FlowNode, (FormattedText Name, FormattedText Stats)> _nodeText = new();
    private readonly Dictionary<FlowEdge, (FormattedText Start, FormattedText End)> _edgeText = new();

    private static readonly Typeface Regular = new(FontFamily.Parse("Segoe UI"));
    private static readonly Typeface SemiBold = new(FontFamily.Parse("Segoe UI"), FontStyle.Normal, FontWeight.SemiBold);

    private static readonly IBrush NodeFill = Brush("#FFFFFF");
    private static readonly IBrush NodeFillSource = Brush("#E8F6EC");
    private static readonly IBrush NodeFillSink = Brush("#E8F0FB");
    private static readonly IBrush NodeStroke = Brush("#CBD5E1");
    private static readonly IBrush SourceStroke = Brush("#16A34A");
    private static readonly IBrush SinkStroke = Brush("#2563B8");
    private static readonly IBrush TextBrush = Brush("#1E293B");
    private static readonly IBrush MutedBrush = Brush("#64748B");
    private static readonly IBrush AccentBrush = Brush("#EA580C");
    private static readonly IBrush BackBrush = Brush("#DC2626");
    private static readonly IBrush LabelBack = Brush("#F8FAFC");
    private static readonly IBrush LabelStroke = Brush("#E2E8F0");
    private static readonly IBrush BadBrush = Brush("#DC2626");
    private static readonly IBrush WhiteBrush = Brush("#FFFFFF");

    public bool ShowLabels { get; set; } = true;
    public bool ChainHighlight { get; set; } = true;

    public event Action<FlowNode>? NodeSelected;
    public event Action<FlowEdge>? EdgeSelected;
    public event Action? SelectionCleared;
    public event Action<FlowNode>? HideRequested;
    public event Action? ShowAllRequested;
    public event Action<FlowNode, bool>? OnlyRequested;
    public event Action<FlowNode>? FocusRequested;

    public GraphView()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Antialias);
        SizeChanged += (_, _) =>
        {
            if (_needsFit) Fit();
        };
    }

    private static IBrush Brush(string hex)
    {
        var brush = new SolidColorBrush(Color.Parse(hex));
        brush.ToImmutable();
        return brush;
    }

    // ================= публичное API =================

    public void SetGraph(FlowGraph? graph)
    {
        _graph = graph;
        _selectedNode = null;
        _selectedEdge = null;
        _searchMatches.Clear();
        _searchOrder.Clear();
        _searchIndex = -1;
        _nodeText.Clear();
        _edgeText.Clear();
        _dragNode = null;
        _needsFit = true;
        Fit();
        InvalidateVisual();
    }

    public void SetSelection(FlowNode? node, FlowEdge? edge)
    {
        if (ReferenceEquals(_selectedNode, node) && ReferenceEquals(_selectedEdge, edge)) return;
        _selectedNode = node;
        _selectedEdge = edge;
        InvalidateVisual();
    }

    public void SetOptions(bool showLabels, bool chainHighlight)
    {
        ShowLabels = showLabels;
        ChainHighlight = chainHighlight;
        InvalidateVisual();
    }

    public float Fit()
    {
        if (_graph is null || Bounds.Width < 20 || Bounds.Height < 20) return 1;
        var b = _graph.Bounds;
        if (b.Width <= 0 || b.Height <= 0) return 1;
        var scale = Math.Min(Bounds.Width / b.Width, Bounds.Height / b.Height);
        scale = Math.Clamp(scale, 0.05, 2.5);
        _scale = scale;
        _offsetX = -b.X * scale + (Bounds.Width - b.Width * scale) / 2;
        _offsetY = -b.Y * scale + (Bounds.Height - b.Height * scale) / 2;
        _needsFit = false;
        InvalidateVisual();
        return (float)scale;
    }

    public void CenterOn(FlowEdge edge)
    {
        if (edge.Samples.Length == 0 || Bounds.Width < 20) return;
        var mid = edge.Samples[edge.Samples.Length / 2];
        CenterOnContentPoint(new Point(mid.X, mid.Y));
    }

    public void CenterOnNode(FlowNode node)
    {
        CenterOnContentPoint(new Point(node.X + node.W / 2, node.Y + node.H / 2));
    }

    private void CenterOnContentPoint(Point content)
    {
        _scale = 1;
        _offsetX = Bounds.Width / 2 - content.X;
        _offsetY = Bounds.Height / 2 - content.Y;
        _needsFit = false;
        InvalidateVisual();
    }

    public int HighlightSearch(string? text)
    {
        _searchMatches.Clear();
        _searchOrder.Clear();
        _searchIndex = -1;
        if (_graph is not null && !string.IsNullOrWhiteSpace(text))
        {
            foreach (var node in _graph.Nodes
                         .Where(n => n.Name.IndexOf(text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                         .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
            {
                _searchMatches.Add(node);
                _searchOrder.Add(node);
            }
        }

        InvalidateVisual();
        return _searchMatches.Count;
    }

    public void SelectFirstMatch()
    {
        _searchIndex = -1;
        SelectNextMatch();
    }

    public void SelectNextMatch()
    {
        if (_searchOrder.Count == 0) return;
        _searchIndex = (_searchIndex + 1) % _searchOrder.Count;
        var node = _searchOrder[_searchIndex];
        NodeSelected?.Invoke(node);
        CenterOnNode(node);
    }

    // ================= отрисовка =================

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_graph is null || _graph.Nodes.Count == 0) return;

        context.FillRectangle(Brush("#F5F6F8"), new Rect(0, 0, Bounds.Width, Bounds.Height));

        HashSet<FlowNode>? hiNodes = null;
        HashSet<FlowEdge>? hiEdges = null;
        if (_selectedEdge is not null)
        {
            hiEdges = new HashSet<FlowEdge> { _selectedEdge };
            hiNodes = new HashSet<FlowNode> { _selectedEdge.Src, _selectedEdge.Dst };
            if (ChainHighlight)
            {
                foreach (var e in _graph.ChainEdges(_selectedEdge.Dst, true, false)) { hiEdges.Add(e); hiNodes.Add(e.Src); hiNodes.Add(e.Dst); }
                foreach (var e in _graph.ChainEdges(_selectedEdge.Src, false, true)) { hiEdges.Add(e); hiNodes.Add(e.Src); hiNodes.Add(e.Dst); }
            }
        }
        else if (_selectedNode is not null)
        {
            hiNodes = new HashSet<FlowNode> { _selectedNode };
            hiEdges = ChainHighlight
                ? _graph.ChainEdges(_selectedNode, true, true)
                : new HashSet<FlowEdge>(_selectedNode.In.Concat(_selectedNode.Out));
            foreach (var e in hiEdges) { hiNodes.Add(e.Src); hiNodes.Add(e.Dst); }
        }

        using (context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offsetX, _offsetY)))
        {
            DrawEdges(context, hiEdges);
            if (ShowLabels) DrawEdgeLabels(context, hiEdges);
            DrawNodes(context, hiNodes);
        }
    }

    private void DrawEdges(DrawingContext context, HashSet<FlowEdge>? highlighted)
    {
        if (_graph is null) return;
        foreach (var edge in _graph.Edges)
        {
            if (edge.Samples.Length < 2) continue;
            var on = highlighted is null || highlighted.Contains(edge);
            var brush = edge.IsBack ? BackBrush : Palette.ForProduct(edge.MainProduct);
            var opacity = on ? 0.9 : 0.08;
            var thickness = edge.Thickness * (highlighted is not null && on ? 1.15 : 1.0);
            var pen = new Pen(brush, thickness);
            if (edge.IsBack) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            using (context.PushOpacity(opacity))
            {
                context.DrawGeometry(null, pen, BuildGeometry(edge.Samples));
                context.DrawGeometry(brush, null, BuildArrow(edge));
            }
        }
    }

    private void DrawEdgeLabels(DrawingContext context, HashSet<FlowEdge>? highlighted)
    {
        if (_graph is null) return;
        var nodeRects = _graph.Nodes.Select(n => new Rect(n.X - 3, n.Y - 3, n.W + 6, n.H + 6)).ToArray();
        foreach (var edge in _graph.Edges)
        {
            if (edge.Samples.Length < 2) continue;
            var on = highlighted is null || highlighted.Contains(edge);
            if (!on) continue;
            var texts = EdgeText(edge);
            PlaceLabel(context, texts.Start, edge, atStart: true, nodeRects);
            PlaceLabel(context, texts.End, edge, atStart: false, nodeRects);
        }
    }

    private void PlaceLabel(DrawingContext context, FormattedText text, FlowEdge edge, bool atStart, Rect[] nodeRects)
    {
        var samples = edge.Samples;
        var last = samples.Length - 1;
        var w = text.Width + 8;
        var h = text.Height + 4;
        var percentages = atStart ? new[] { 8, 16, 25, 38, 50 } : new[] { 92, 84, 75, 62, 50 };
        var placed = false;
        double x = 0, y = 0;
        foreach (var pct in percentages)
        {
            var index = Math.Clamp(pct * last / 100, 0, last);
            var p = samples[index];
            x = p.X - w / 2;
            y = p.Y - h / 2 - (atStart ? 0 : 0);
            var rect = new Rect(x, y, w, h);
            if (nodeRects.Any(r => r.Intersects(rect))) continue;
            placed = true;
            break;
        }

        if (!placed)
        {
            var p = samples[last / 2];
            x = p.X - w / 2;
            y = p.Y - h - 4;
        }

        context.DrawRectangle(LabelBack, new Pen(LabelStroke, 0.8), new Rect(x, y, w, h), 4, 4);
        context.DrawText(text, new Point(x + 4, y + 2));
    }

    private void DrawNodes(DrawingContext context, HashSet<FlowNode>? highlighted)
    {
        if (_graph is null) return;
        foreach (var node in _graph.Nodes)
        {
            var on = highlighted is null || highlighted.Contains(node);
            var selected = ReferenceEquals(node, _selectedNode)
                           || (_selectedEdge is not null && (ReferenceEquals(node, _selectedEdge.Src) || ReferenceEquals(node, _selectedEdge.Dst)));
            var search = _searchMatches.Contains(node);
            var rect = new Rect(node.X, node.Y, node.W, node.H);

            using (context.PushOpacity(on ? 1.0 : 0.22))
            {
                var fill = node.IsSource ? NodeFillSource : node.IsSink ? NodeFillSink : NodeFill;
                var stroke = selected ? AccentBrush : node.IsSource ? SourceStroke : node.IsSink ? SinkStroke : NodeStroke;
                var pen = new Pen(stroke, selected ? 2.4 : 1.2);
                context.DrawRectangle(fill, pen, rect, 8, 8);

                if (search)
                    context.DrawRectangle(null, new Pen(AccentBrush, 2, new DashStyle(new double[] { 3, 2 }, 0)), rect.Inflate(3), 10, 10);

                var (name, stats) = NodeText(node);
                var textTop = rect.Y + (rect.Height - (name.Height + stats.Height + 2)) / 2;
                context.DrawText(name, new Point(rect.X + 9, textTop));
                context.DrawText(stats, new Point(rect.X + 9, textTop + name.Height + 2));
            }
        }
    }

    private static Geometry BuildGeometry(GraphPoint[] samples)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(samples[0].X, samples[0].Y), false);
            for (var i = 1; i < samples.Length; i++) ctx.LineTo(new Point(samples[i].X, samples[i].Y));
            ctx.EndFigure(false);
        }
        return geometry;
    }

    private static Geometry BuildArrow(FlowEdge edge)
    {
        var samples = edge.Samples;
        var tip = samples[^1];
        var prev = samples[^2];
        var dx = tip.X - prev.X;
        var dy = tip.Y - prev.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return new StreamGeometry();
        dx /= len;
        dy /= len;
        var px = -dy;
        var py = dx;
        var l = Math.Max(9, edge.Thickness * 0.9 + 3);
        var t2 = new Point(tip.X - dx * 2, tip.Y - dy * 2);
        var b = new Point(t2.X - dx * l, t2.Y - dy * l);
        var p1 = new Point(b.X + px * l * 0.45, b.Y + py * l * 0.45);
        var p2 = new Point(b.X - px * l * 0.45, b.Y - py * l * 0.45);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(t2.X, t2.Y), true);
            ctx.LineTo(new Point(p1.X, p1.Y));
            ctx.LineTo(new Point(p2.X, p2.Y));
            ctx.EndFigure(true);
        }
        return geometry;
    }

    private (FormattedText Name, FormattedText Stats) NodeText(FlowNode node)
    {
        if (_nodeText.TryGetValue(node, out var cached)) return cached;
        var name = new FormattedText(node.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            SemiBold, 12, TextBrush)
        {
            MaxTextWidth = node.W - 18,
            Trimming = TextTrimming.CharacterEllipsis
        };
        var statsText = node.IsSource
            ? "расход " + Fmt.Mass(node.OutMass)
            : node.IsSink
                ? "приход " + Fmt.Mass(node.InMass)
                : "приход " + Fmt.Mass(node.InMass) + " → расход " + Fmt.Mass(node.OutMass);
        var stats = new FormattedText(statsText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Regular, 9.5, MutedBrush)
        {
            MaxTextWidth = node.W - 18,
            Trimming = TextTrimming.CharacterEllipsis
        };
        _nodeText[node] = (name, stats);
        return (name, stats);
    }

    private (FormattedText Start, FormattedText End) EdgeText(FlowEdge edge)
    {
        if (_edgeText.TryGetValue(edge, out var cached)) return cached;
        string start, end;
        if (edge.Count == 1)
        {
            var op = edge.Ops[0];
            start = Fmt.Mass(op.SourceMass ?? edge.Mass) + " · " + TimeRange(op);
            end = Fmt.Mass(op.ReceiverMass ?? op.SourceMass ?? edge.Mass) + " · " + TimeRange(op);
        }
        else
        {
            start = Fmt.Mass(edge.Mass) + (edge.Count > 1 ? " ×" + edge.Count : "");
            end = start;
        }

        var texts = (
            new FormattedText(start, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, 9.5, TextBrush),
            new FormattedText(end, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, 9.5, TextBrush));
        _edgeText[edge] = texts;
        return texts;
    }

    private static string TimeRange(Operation op)
    {
        if (op.Start == DateTime.MinValue) return "?";
        if (op.End is null || op.End <= op.Start) return op.Start.ToString("HH:mm") + "-...";
        return op.Start.Date == op.End.Value.Date
            ? op.Start.ToString("HH:mm") + "-" + op.End.Value.ToString("HH:mm")
            : op.Start.ToString("dd.MM HH:mm") + "-" + op.End.Value.ToString("dd.MM HH:mm");
    }

    // ================= ввод =================

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pointer = e.GetPosition(this);
        var contentBefore = ToContent(pointer);
        var factor = e.Delta.Y > 0 ? 1.15 : 1 / 1.15;
        _scale = Math.Clamp(_scale * factor, 0.05, 4);
        _offsetX = pointer.X - contentBefore.X * _scale;
        _offsetY = pointer.Y - contentBefore.Y * _scale;
        _needsFit = false;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_graph is null) return;
        var point = e.GetPosition(this);
        var content = ToContent(point);
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsRightButtonPressed)
        {
            var node = HitNode(content);
            if (node is not null) ShowNodeMenu(node);
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed) return;

        _downPoint = point;
        var hit = HitNode(content);
        if (hit is not null)
        {
            _dragNode = hit;
            _dragStart = content;
            _dragOriginX = hit.X;
            _dragOriginY = hit.Y;
            _downOnBackground = false;
            NodeSelected?.Invoke(hit);
            if (e.ClickCount >= 2) FocusRequested?.Invoke(hit);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        var edge = HitEdge(content);
        if (edge is not null)
        {
            EdgeSelected?.Invoke(edge);
            _downOnBackground = false;
            e.Handled = true;
            return;
        }

        _panning = true;
        _panStart = point;
        _downOnBackground = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);

        if (_dragNode is not null)
        {
            var content = ToContent(point);
            _dragNode.X = _dragOriginX + (content.X - _dragStart.X);
            _dragNode.Y = _dragOriginY + (content.Y - _dragStart.Y);
            _graph?.Reroute();
            _edgeText.Clear();
            InvalidateVisual();
            return;
        }

        if (_panning)
        {
            _offsetX += point.X - _panStart.X;
            _offsetY += point.Y - _panStart.Y;
            _panStart = point;
            _needsFit = false;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var wasDraggingNode = _dragNode is not null;
        var point = e.GetPosition(this);
        var moved = Math.Abs(point.X - _downPoint.X) + Math.Abs(point.Y - _downPoint.Y) > 4;

        _dragNode = null;
        _panning = false;
        e.Pointer.Capture(null);

        if (!wasDraggingNode && !moved && _downOnBackground)
            SelectionCleared?.Invoke();

        _downOnBackground = false;
        InvalidateVisual();
    }

    private Point ToContent(Point screen) => new((screen.X - _offsetX) / _scale, (screen.Y - _offsetY) / _scale);

    private FlowNode? HitNode(Point content)
    {
        if (_graph is null) return null;
        for (var i = _graph.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _graph.Nodes[i];
            if (content.X >= n.X && content.X <= n.X + n.W && content.Y >= n.Y && content.Y <= n.Y + n.H) return n;
        }
        return null;
    }

    private FlowEdge? HitEdge(Point content)
    {
        if (_graph is null) return null;
        FlowEdge? best = null;
        var bestDistance = double.MaxValue;
        foreach (var edge in _graph.Edges)
        {
            var samples = edge.Samples;
            for (var i = 1; i < samples.Length; i++)
            {
                var d = DistanceToSegment(content, samples[i - 1].X, samples[i - 1].Y, samples[i].X, samples[i].Y);
                var limit = Math.Max(6, edge.Thickness / 2 + 4);
                if (d <= limit && d < bestDistance)
                {
                    bestDistance = d;
                    best = edge;
                }
            }
        }
        return best;
    }

    private static double DistanceToSegment(Point p, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-9) return Math.Sqrt((p.X - ax) * (p.X - ax) + (p.Y - ay) * (p.Y - ay));
        var t = Math.Clamp(((p.X - ax) * dx + (p.Y - ay) * dy) / lenSq, 0, 1);
        var x = ax + t * dx;
        var y = ay + t * dy;
        return Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));
    }

    private void ShowNodeMenu(FlowNode node)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        var only = new MenuItem { Header = "Показать только этот объект" };
        only.Click += (_, _) => OnlyRequested?.Invoke(node, false);
        var chain = new MenuItem { Header = "Показать только цепочку объекта" };
        chain.Click += (_, _) => OnlyRequested?.Invoke(node, true);
        var focus = new MenuItem { Header = "Перейти к объекту (вписать)" };
        focus.Click += (_, _) => FocusRequested?.Invoke(node);
        var hide = new MenuItem { Header = "Спрятать объект" };
        hide.Click += (_, _) => HideRequested?.Invoke(node);
        var showAll = new MenuItem { Header = "Показать все спрятанные" };
        showAll.Click += (_, _) => ShowAllRequested?.Invoke();
        menu.Items.Add(focus);
        menu.Items.Add(only);
        menu.Items.Add(chain);
        menu.Items.Add(new Separator());
        menu.Items.Add(hide);
        menu.Items.Add(showAll);
        menu.Open(this);
    }
}

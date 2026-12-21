using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpsViz2.Core.Pi;

namespace OpsViz2.Controls;

/// <summary>
/// Интерактивный график тренда: видимые серии, авто-масштаб по окну,
/// наведение (крестовина и подсказка «время + значения тегов»),
/// зум выделением мышью, колесо — масштаб, правая кнопка — сдвиг,
/// двойной клик — сброс масштаба.
/// </summary>
public sealed class TrendChart : Control
{
    private List<PiSeries> _series = new();
    private readonly HashSet<string> _visible = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _fullFrom, _fullTo, _viewFrom, _viewTo;
    private Point? _hover;
    private Point? _dragStart, _dragCurrent;
    private bool _draggingZoom;
    private bool _panning;
    private Point _panStart;
    private DateTime _panViewFrom, _panViewTo;
    private Rect _plot;

    public event Action? ViewChanged;

    public DateTime ViewFrom => _viewFrom;
    public DateTime ViewTo => _viewTo;
    public DateTime FullFrom => _fullFrom;
    public DateTime FullTo => _fullTo;

    private static readonly Typeface Regular = new(FontFamily.Parse("Segoe UI"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#1E293B"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.Parse("#E2E8F0"));
    private static readonly IBrush AxisBrush = new SolidColorBrush(Color.Parse("#94A3B8"));
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#F5F6F8"));
    private static readonly IBrush WhiteBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush TooltipBorder = new SolidColorBrush(Color.Parse("#CBD5E1"));
    private static readonly IBrush SelectionFill = new SolidColorBrush(Color.Parse("#33EA580C"));
    private static readonly IBrush SelectionStroke = new SolidColorBrush(Color.Parse("#EA580C"));

    public TrendChart()
    {
        ClipToBounds = true;
    }

    public void SetData(List<PiSeries> series, DateTime from, DateTime to, IEnumerable<string>? visibleTags = null, bool resetView = true)
    {
        _series = series;
        var newFullFrom = from;
        var newFullTo = to > from ? to : from.AddHours(1);
        var rangeChanged = newFullFrom != _fullFrom || newFullTo != _fullTo;
        _fullFrom = newFullFrom;
        _fullTo = newFullTo;
        if (resetView || rangeChanged || _viewTo <= _viewFrom)
        {
            _viewFrom = _fullFrom;
            _viewTo = _fullTo;
        }
        else
        {
            if (_viewFrom < _fullFrom) _viewFrom = _fullFrom;
            if (_viewTo > _fullTo) _viewTo = _fullTo;
            if (_viewTo <= _viewFrom) { _viewFrom = _fullFrom; _viewTo = _fullTo; }
        }
        _visible.Clear();
        if (visibleTags is not null)
            foreach (var tag in visibleTags) _visible.Add(tag);
        else
            foreach (var s in series) _visible.Add(s.Tag);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void SetVisibleTags(IEnumerable<string> tags)
    {
        _visible.Clear();
        foreach (var tag in tags) _visible.Add(tag);
        InvalidateVisual();
    }

    public void ResetZoom()
    {
        _viewFrom = _fullFrom;
        _viewTo = _fullTo;
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    private List<PiSeries> VisibleSeries() => _series.Where(s => _visible.Contains(s.Tag)).ToList();

    private DateTime XToTime(double x)
    {
        var frac = _plot.Width <= 0 ? 0 : Math.Clamp((x - _plot.X) / _plot.Width, 0, 1);
        return _viewFrom + TimeSpan.FromTicks((long)((_viewTo - _viewFrom).Ticks * frac));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));
        if (width < 160 || height < 120) return;

        _plot = new Rect(84, 18, Math.Max(10, width - 84 - 22), Math.Max(10, height - 18 - 42));
        var visible = VisibleSeries().Where(s => s.Points.Any(p => p.Value.HasValue)).ToList();

        if (visible.Count == 0)
        {
            var message = _series.Count == 0
                ? "Данные ещё не прочитаны: отметьте теги слева и нажмите «Читать из PI»."
                : "Сейчас не выбрано ни одного тега с данными — отметьте теги слева.";
            DrawText(context, message, new Point(Math.Max(10, width / 2 - 250), height / 2 - 8), 13, MutedBrush);
            return;
        }

        var from = _viewFrom;
        var to = _viewTo;
        var valuesInView = visible
            .SelectMany(s => s.Points)
            .Where(p => p.Value.HasValue && p.Time >= from && p.Time <= to)
            .Select(p => p.Value!.Value)
            .ToList();
        if (valuesInView.Count == 0)
        {
            // окно зумировано в участок без данных — масштаб по всей видимой серии
            valuesInView = visible.SelectMany(s => s.Points).Where(p => p.Value.HasValue).Select(p => p.Value!.Value).ToList();
        }
        var min = valuesInView.Min();
        var max = valuesInView.Max();
        if (Math.Abs(max - min) < 1e-9)
        {
            var pad0 = Math.Abs(min) < 1e-9 ? 1 : Math.Abs(min) * 0.05;
            min -= pad0;
            max += pad0;
        }
        else
        {
            var pad = (max - min) * 0.05;
            min -= pad;
            max += pad;
        }

        var plot = _plot;
        double X(DateTime t) => plot.X + (t - from).TotalSeconds / (to - from).TotalSeconds * plot.Width;
        double Y(double v) => plot.Y + (max - v) / (max - min) * plot.Height;

        var gridPen = new Pen(GridBrush, 1);
        for (var i = 0; i <= 4; i++)
        {
            var v = min + (max - min) * i / 4;
            var y = Y(v);
            context.DrawLine(gridPen, new Point(plot.X, y), new Point(plot.Right, y));
            DrawText(context, v.ToString("0.###", CultureInfo.CurrentCulture), new Point(6, y - 8), 10.5, MutedBrush);
        }

        var timeFormat = (to - from).TotalDays >= 2 ? "dd.MM HH:mm" : "HH:mm";
        if ((to - from).TotalDays >= 30) timeFormat = "dd.MM";
        for (var i = 0; i <= 4; i++)
        {
            var t = from + TimeSpan.FromSeconds((to - from).TotalSeconds * i / 4);
            var x = X(t);
            context.DrawLine(gridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            DrawText(context, t.ToString(timeFormat, CultureInfo.CurrentCulture), new Point(x - 28, plot.Bottom + 7), 10.5, MutedBrush);
        }

        var axisPen = new Pen(AxisBrush, 1.2);
        context.DrawLine(axisPen, new Point(plot.X, plot.Y), new Point(plot.X, plot.Bottom));
        context.DrawLine(axisPen, new Point(plot.X, plot.Bottom), new Point(plot.Right, plot.Bottom));

        using (context.PushClip(plot))
        {
            foreach (var series in visible)
            {
                var brush = Palette.ForProduct(series.Tag);
                var pen = new Pen(brush, 1.7);
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    var figureOpen = false;
                    foreach (var point in series.Points)
                    {
                        if (!point.Value.HasValue)
                        {
                            if (figureOpen) { ctx.EndFigure(false); figureOpen = false; }
                            continue;
                        }
                        var pt = new Point(X(point.Time), Y(point.Value.Value));
                        if (!figureOpen) { ctx.BeginFigure(pt, false); figureOpen = true; }
                        else ctx.LineTo(pt);
                    }
                    if (figureOpen) ctx.EndFigure(false);
                }
                context.DrawGeometry(null, pen, geometry);
            }
        }

        if (_draggingZoom && _dragStart.HasValue && _dragCurrent.HasValue)
        {
            var x1 = Math.Clamp(Math.Min(_dragStart.Value.X, _dragCurrent.Value.X), plot.X, plot.Right);
            var x2 = Math.Clamp(Math.Max(_dragStart.Value.X, _dragCurrent.Value.X), plot.X, plot.Right);
            if (x2 - x1 > 1)
            {
                var rect = new Rect(x1, plot.Y, x2 - x1, plot.Height);
                context.DrawRectangle(SelectionFill, new Pen(SelectionStroke, 1), rect);
            }
        }
        else if (_hover is { } hp && plot.Contains(hp) && !_panning)
        {
            DrawHover(context, hp, plot, X, Y, visible);
        }
    }

    private void DrawHover(DrawingContext context, Point hp, Rect plot, Func<DateTime, double> X, Func<double, double> Y,
        List<PiSeries> visible)
    {
        var baseSeries = visible.FirstOrDefault(s => s.Points.Any(p => p.Value.HasValue));
        if (baseSeries is null) return;
        var cursorTime = XToTime(hp.X);
        var nearest = baseSeries.Points
            .Where(p => p.Value.HasValue)
            .OrderBy(p => Math.Abs((p.Time - cursorTime).Ticks))
            .FirstOrDefault();
        if (nearest is null) return;

        var tx = X(nearest.Time);
        var crossPen = new Pen(new SolidColorBrush(Color.Parse("#94A3B8")), 1, new DashStyle(new double[] { 4, 3 }, 0));
        context.DrawLine(crossPen, new Point(tx, plot.Y), new Point(tx, plot.Bottom));

        var lines = new List<(string Text, IBrush? Swatch)>
        {
            (nearest.Time.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture), null)
        };

        var shown = 0;
        foreach (var series in visible)
        {
            if (shown >= 10)
            {
                lines.Add(("… ещё " + (visible.Count - shown), null));
                break;
            }
            var point = series.Points.OrderBy(p => Math.Abs((p.Time - nearest.Time).Ticks)).FirstOrDefault();
            var valueText = point?.Value.HasValue == true
                ? point.Value.Value.ToString("0.###", CultureInfo.CurrentCulture)
                : "нет данных";
            lines.Add((series.Tag + ": " + valueText, Palette.ForProduct(series.Tag)));
            if (point?.Value.HasValue == true)
            {
                var px = X(point.Time);
                var py = Y(point.Value.Value);
                if (px >= plot.X - 1 && px <= plot.Right + 1)
                    context.DrawEllipse(Palette.ForProduct(series.Tag), new Pen(WhiteBrush, 1.2), new Point(px, py), 3.2, 3.2);
            }
            shown++;
        }

        var formatted = new List<FormattedText>();
        foreach (var (text, _) in lines)
            formatted.Add(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, 11.5, TextBrush));
        var boxWidth = formatted.Max(f => f.Width) + 30;
        var lineHeight = formatted[0].Height + 3;
        var boxHeight = lineHeight * lines.Count + 10;

        var bx = hp.X + 14;
        if (bx + boxWidth > Bounds.Width - 4) bx = hp.X - boxWidth - 14;
        if (bx < plot.X + 2) bx = plot.X + 2;
        var by = plot.Y + 4;
        if (by + boxHeight > Bounds.Height - 4) by = Math.Max(4, Bounds.Height - boxHeight - 4);

        context.DrawRectangle(WhiteBrush, new Pen(TooltipBorder, 1), new Rect(bx, by, boxWidth, boxHeight), 5, 5);
        var ty = by + 5;
        for (var i = 0; i < lines.Count; i++)
        {
            var textX = bx + 8;
            if (lines[i].Swatch is { } swatch)
            {
                context.DrawRectangle(swatch, null, new Rect(bx + 8, ty + 3, 9, 9), 1.5, 1.5);
                textX = bx + 22;
            }
            context.DrawText(formatted[i], new Point(textX, ty));
            ty += lineHeight;
        }
    }

    private static void DrawText(DrawingContext context, string text, Point origin, double size, IBrush brush)
    {
        if (string.IsNullOrEmpty(text)) return;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, size, brush);
        context.DrawText(formatted, origin);
    }

    // ================= ввод =================

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        if (_plot.Width < 10 || !_plot.Contains(pos)) return;
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsRightButtonPressed)
        {
            _panning = true;
            _panStart = pos;
            _panViewFrom = _viewFrom;
            _panViewTo = _viewTo;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            if (e.ClickCount >= 2)
            {
                ResetZoom();
                e.Handled = true;
                return;
            }
            _draggingZoom = true;
            _dragStart = pos;
            _dragCurrent = pos;
            _hover = null;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_panning)
        {
            var span = _panViewTo - _panViewFrom;
            var dx = pos.X - _panStart.X;
            var dt = TimeSpan.FromSeconds(-dx / Math.Max(1, _plot.Width) * span.TotalSeconds);
            var newFrom = _panViewFrom + dt;
            var newTo = _panViewTo + dt;
            if (newFrom < _fullFrom) { newFrom = _fullFrom; newTo = newFrom + span; }
            if (newTo > _fullTo) { newTo = _fullTo; newFrom = newTo - span; }
            if (newFrom < _fullFrom) newFrom = _fullFrom;
            _viewFrom = newFrom;
            _viewTo = newTo;
            InvalidateVisual();
            return;
        }

        if (_draggingZoom && _dragStart.HasValue)
        {
            _dragCurrent = pos;
            InvalidateVisual();
            return;
        }

        _hover = _plot.Contains(pos) ? pos : null;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);

        if (_panning)
        {
            _panning = false;
            e.Pointer.Capture(null);
            ViewChanged?.Invoke();
            InvalidateVisual();
            return;
        }

        if (_draggingZoom)
        {
            _draggingZoom = false;
            e.Pointer.Capture(null);
            if (_dragStart.HasValue)
            {
                var x1 = Math.Clamp(Math.Min(_dragStart.Value.X, pos.X), _plot.X, _plot.Right);
                var x2 = Math.Clamp(Math.Max(_dragStart.Value.X, pos.X), _plot.X, _plot.Right);
                if (x2 - x1 >= 6)
                {
                    var t1 = XToTime(x1);
                    var t2 = XToTime(x2);
                    if (t2 - t1 > TimeSpan.FromSeconds(1))
                    {
                        _viewFrom = t1;
                        _viewTo = t2;
                        ViewChanged?.Invoke();
                    }
                }
                _dragStart = null;
                _dragCurrent = null;
            }
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover is not null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pos = e.GetPosition(this);
        if (_plot.Width < 10 || !_plot.Contains(pos)) return;

        var factor = e.Delta.Y > 0 ? 0.8 : 1.25;
        var fullTicks = (_fullTo - _fullFrom).Ticks;
        var spanTicks = (_viewTo - _viewFrom).Ticks;
        var newSpan = Math.Clamp((long)(spanTicks * factor), Math.Min(fullTicks, TimeSpan.FromMinutes(1).Ticks), fullTicks);
        var frac = Math.Clamp((pos.X - _plot.X) / _plot.Width, 0, 1);
        var cursorTime = _viewFrom + TimeSpan.FromTicks((long)(spanTicks * frac));
        var newFrom = cursorTime - TimeSpan.FromTicks((long)(newSpan * frac));
        var newTo = newFrom + TimeSpan.FromTicks(newSpan);
        if (newFrom < _fullFrom) { newFrom = _fullFrom; newTo = newFrom + TimeSpan.FromTicks(newSpan); }
        if (newTo > _fullTo) { newTo = _fullTo; newFrom = newTo - TimeSpan.FromTicks(newSpan); }
        if (newFrom < _fullFrom) newFrom = _fullFrom;
        _viewFrom = newFrom;
        _viewTo = newTo;
        _hover = pos;
        e.Handled = true;
        ViewChanged?.Invoke();
        InvalidateVisual();
    }
}

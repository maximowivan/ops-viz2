using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpsViz2.Core.Pi;

namespace OpsViz2.Controls;

/// <summary>Свой график тренда: несколько тегов, оси времени/значений, сетка, легенда.</summary>
public sealed class TrendChart : Control
{
    private List<PiSeries> _series = new();
    private DateTime _from;
    private DateTime _to;

    private static readonly Typeface Regular = new(FontFamily.Parse("Segoe UI"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#1E293B"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.Parse("#E2E8F0"));
    private static readonly IBrush AxisBrush = new SolidColorBrush(Color.Parse("#94A3B8"));
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#F5F6F8"));

    public void SetData(List<PiSeries> series, DateTime from, DateTime to)
    {
        _series = series;
        _from = from;
        _to = to;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));

        if (width < 120 || height < 100) return;

        var withPoints = _series.Where(s => s.Points.Any(p => p.Value.HasValue)).ToList();
        if (withPoints.Count == 0)
        {
            DrawText(context, "Нет значений для графика. Нажмите «Читать из PI».", new Point(width / 2 - 180, height / 2 - 10),
                13, MutedBrush);
            return;
        }

        var from = _from;
        var to = _to > _from ? _to : _from.AddHours(1);
        var values = withPoints.SelectMany(s => s.Points).Where(p => p.Value.HasValue).Select(p => p.Value!.Value).ToList();
        var min = values.Min();
        var max = values.Max();
        if (Math.Abs(max - min) < 1e-9)
        {
            var pad = Math.Abs(min) < 1e-9 ? 1 : Math.Abs(min) * 0.05;
            min -= pad;
            max += pad;
        }
        else
        {
            var pad = (max - min) * 0.05;
            min -= pad;
            max += pad;
        }

        const double left = 70, right = 20, top = 34, bottom = 34;
        var plot = new Rect(left, top, width - left - right, height - top - bottom);
        if (plot.Width < 20 || plot.Height < 20) return;

        double X(DateTime t) => plot.X + (t - from).TotalSeconds / (to - from).TotalSeconds * plot.Width;
        double Y(double v) => plot.Y + (max - v) / (max - min) * plot.Height;

        // сетка и подписи Y
        var gridPen = new Pen(GridBrush, 1);
        for (var i = 0; i <= 4; i++)
        {
            var v = min + (max - min) * i / 4;
            var y = Y(v);
            context.DrawLine(gridPen, new Point(plot.X, y), new Point(plot.Right, y));
            DrawText(context, v.ToString("0.###", CultureInfo.CurrentCulture), new Point(6, y - 8), 10.5, MutedBrush);
        }

        // ось X и подписи времени
        for (var i = 0; i <= 4; i++)
        {
            var t = from + TimeSpan.FromSeconds((to - from).TotalSeconds * i / 4);
            var x = X(t);
            context.DrawLine(gridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            DrawText(context, t.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture), new Point(x - 28, plot.Bottom + 6), 10.5, MutedBrush);
        }

        var axisPen = new Pen(AxisBrush, 1.2);
        context.DrawLine(axisPen, new Point(plot.X, plot.Y), new Point(plot.X, plot.Bottom));
        context.DrawLine(axisPen, new Point(plot.X, plot.Bottom), new Point(plot.Right, plot.Bottom));

        // линии
        var legendIndex = 0;
        foreach (var series in withPoints)
        {
            var brush = Palette.ForProduct(series.Tag);
            var pen = new Pen(brush, 1.6);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                var figureOpen = false;
                foreach (var point in series.Points)
                {
                    if (!point.Value.HasValue)
                    {
                        if (figureOpen)
                        {
                            ctx.EndFigure(false);
                            figureOpen = false;
                        }
                        continue;
                    }
                    var pt = new Point(X(point.Time), Y(point.Value.Value));
                    if (!figureOpen)
                    {
                        ctx.BeginFigure(pt, false);
                        figureOpen = true;
                    }
                    else
                    {
                        ctx.LineTo(pt);
                    }
                }
                if (figureOpen) ctx.EndFigure(false);
            }
            context.DrawGeometry(null, pen, geometry);

            // легенда вверху слева (не больше 12)
            if (legendIndex < 12)
            {
                var lx = plot.X + 4 + (legendIndex / 6) * 220;
                var ly = 10 + (legendIndex % 6) * 15;
                context.DrawLine(new Pen(brush, 2.5), new Point(lx, ly + 6), new Point(lx + 16, ly + 6));
                DrawText(context, series.Tag, new Point(lx + 20, ly - 1), 10.5, TextBrush);
            }
            legendIndex++;
        }
    }

    private static void DrawText(DrawingContext context, string text, Point origin, double size, IBrush brush)
    {
        if (string.IsNullOrEmpty(text)) return;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, size, brush);
        context.DrawText(formatted, origin);
    }
}

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Export;
using OpsViz2.Core.Pi;
using OpsViz2.Services;

namespace OpsViz2.Views;

/// <summary>Свой тренд по тегам отмеченных операций (замена листа «Тренд» / ProcessBook PDI).</summary>
public partial class TrendWindow : Window
{
    private readonly List<string> _tags;
    private readonly DateTime _from;
    private readonly DateTime _to;
    private readonly string _piServer;
    private List<PiSeries> _series = new();
    private bool _busy;

    public TrendWindow()
    {
        InitializeComponent();
        _tags = new List<string>();
        _from = DateTime.Now.AddHours(-12);
        _to = DateTime.Now;
        _piServer = "10.1.1.30";
    }

    public TrendWindow(List<TagSample> samples, DateTime from, DateTime to, string piServer) : this()
    {
        _tags = samples
            .Select(s => s.Tag)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _from = from;
        _to = to > from ? to : from.AddHours(1);
        _piServer = piServer;
        PeriodText.Text = $"Период: {_from:dd.MM.yy HH:mm} — {_to:dd.MM.yy HH:mm}   Тегов: {_tags.Count}" +
                          (_tags.Count > 12 ? " (в график берутся первые 12)" : "");
        HintText.Text = "Нажмите «Читать из PI».";
        Chart.SetData(new List<PiSeries>(), _from, _to);
    }

    private async void Read_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_tags.Count == 0)
        {
            HintText.Text = "Нет тегов: отметьте операции в «Все операции».";
            return;
        }

        _busy = true;
        ReadButton.IsEnabled = false;
        HintText.Text = "Чтение из PI…";
        try
        {
            var result = await Task.Run(() =>
            {
                var reader = PiAccess.TryCreate(_piServer, out var providerLog);
                if (reader is null)
                    return (Series: new List<PiSeries>(), Provider: (string?)null, Log: providerLog, Error: (string?)null);
                try
                {
                    var series = PiTrend.Collect(reader, _tags, _from, _to, 96, 12);
                    return (Series: series, Provider: (string?)reader.ProviderName, Log: providerLog, Error: (string?)null);
                }
                catch (Exception ex)
                {
                    return (Series: new List<PiSeries>(), Provider: (string?)reader.ProviderName, Log: providerLog, Error: (string?)ex.Message);
                }
                finally
                {
                    reader.Dispose();
                }
            });

            if (result.Provider is null)
            {
                HintText.Text = "PI недоступен: " + result.Log;
                return;
            }
            if (result.Error is not null)
            {
                HintText.Text = $"{result.Provider}: ошибка — {result.Error}";
                return;
            }

            _series = result.Series;
            Chart.SetData(_series, _from, _to);
            var failed = _series.Where(s => s.Error is not null).ToList();
            var points = _series.Sum(s => s.Points.Count(p => p.Value.HasValue));
            var text = $"{result.Provider}: тегов {_series.Count}, точек {points}";
            if (failed.Count > 0) text += $"   ошибки: {string.Join("; ", failed.Take(3).Select(s => s.Tag + " — " + s.Error))}";
            HintText.Text = text;
        }
        catch (Exception ex)
        {
            HintText.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            _busy = false;
            ReadButton.IsEnabled = true;
        }
    }

    private async void SaveCsv_Click(object? sender, RoutedEventArgs e)
    {
        if (_series.Count == 0)
        {
            HintText.Text = "Сначала прочитайте значения из PI.";
            return;
        }
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "trend_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            var rows = new List<IReadOnlyList<string?>>();
            foreach (var series in _series)
                foreach (var point in series.Points)
                    rows.Add(new string?[]
                    {
                        series.Tag,
                        point.Time.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                        point.Value?.ToString("0.###", CultureInfo.InvariantCulture) ?? ""
                    });
            Csv.Write(path, new[] { "Тег", "Момент времени", "Значение" }, rows);
            HintText.Text = "Сохранено: " + path;
        }
        catch (Exception ex)
        {
            HintText.Text = "Ошибка записи: " + ex.Message;
        }
    }
}

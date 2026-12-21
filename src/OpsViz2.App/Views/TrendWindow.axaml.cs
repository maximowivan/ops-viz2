using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpsViz2.Core.Export;
using OpsViz2.Core.Pi;
using OpsViz2.Services;

namespace OpsViz2.Views;

public sealed class TrendTagVm : INotifyPropertyChanged
{
    public string Tag { get; init; } = "";
    public string ShortTag { get; init; } = "";
    public IBrush Brush { get; init; } = Brushes.Gray;

    private bool _selected;
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Свой тренд по тегам отмеченных операций: слева список тегов с галочками,
/// справа интерактивный график (наведение, зум, сдвиг, сброс).
/// </summary>
public partial class TrendWindow : Window
{
    private readonly List<TrendTagVm> _allItems = new();
    private readonly ObservableCollection<TrendTagVm> _filtered = new();
    private readonly Dictionary<string, PiSeries> _series = new(StringComparer.OrdinalIgnoreCase);

    private readonly DateTime _from;
    private readonly DateTime _to;
    private readonly string _piServer;
    private bool _busy;
    private bool _suppressChecks;

    private const int SamplesPerTag = 120;

    public TrendWindow()
    {
        InitializeComponent();
        _from = DateTime.Now.AddHours(-12);
        _to = DateTime.Now;
        _piServer = "10.1.1.30";
        TagList.ItemsSource = _filtered;
        Chart.ViewChanged += UpdateZoomText;
    }

    public TrendWindow(List<string> tags, DateTime from, DateTime to, string piServer) : this()
    {
        _from = from;
        _to = to > from ? to : from.AddHours(1);
        _piServer = piServer;

        var names = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _suppressChecks = true;
        for (var i = 0; i < names.Count; i++)
        {
            var tag = names[i];
            var item = new TrendTagVm
            {
                Tag = tag,
                ShortTag = tag.Length <= 38 ? tag : tag[..35] + "…",
                Brush = Palette.ForProduct(tag),
                IsSelected = i < 3
            };
            _allItems.Add(item);
            _filtered.Add(item);
        }
        _suppressChecks = false;

        PeriodText.Text = $"Период: {_from:dd.MM.yy HH:mm} — {_to:dd.MM.yy HH:mm}";
        UpdateTagCount();
        HintText.Text = names.Count == 0
            ? "Нет тегов: отметьте операции в «Все операции»."
            : "Отметьте теги слева и нажмите «Читать из PI».";
        Chart.SetData(new List<PiSeries>(), _from, _to);
    }

    private List<string> SelectedTags() => _allItems.Where(t => t.IsSelected).Select(t => t.Tag).ToList();

    private void UpdateTagCount()
    {
        var selected = _allItems.Count(t => t.IsSelected);
        var loaded = _series.Count(s => s.Value.Points.Any(p => p.Value.HasValue));
        TagCountText.Text = $"Выбрано: {selected} из {_allItems.Count}" + (loaded > 0 ? $", загружено: {loaded}" : "");
    }

    private void UpdateZoomText()
    {
        if (Chart.FullTo <= Chart.FullFrom) return;
        var zoomed = Chart.ViewFrom != Chart.FullFrom || Chart.ViewTo != Chart.FullTo;
        PeriodText.Text = zoomed
            ? $"Окно: {Chart.ViewFrom:dd.MM.yy HH:mm} — {Chart.ViewTo:dd.MM.yy HH:mm}   (весь период: {Chart.FullFrom:dd.MM HH:mm} — {Chart.FullTo:dd.MM HH:mm})"
            : $"Период: {Chart.FullFrom:dd.MM.yy HH:mm} — {Chart.FullTo:dd.MM.yy HH:mm}";
    }

    private void ApplyVisibility()
    {
        Chart.SetVisibleTags(SelectedTags());
        UpdateTagCount();
        if (_busy) return;
        var selected = SelectedTags();
        var missing = selected.Count(t => !_series.ContainsKey(t) || _series[t].Error is not null);
        if (missing > 0)
            HintText.Text = $"Выбрано тегов: {selected.Count}, ещё не загружено: {missing} — нажмите «Читать из PI».";
    }

    private void FilterBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = (FilterBox.Text ?? "").Trim();
        _filtered.Clear();
        foreach (var item in _allItems)
            if (text.Length == 0 || item.Tag.Contains(text, StringComparison.OrdinalIgnoreCase))
                _filtered.Add(item);
    }

    private void TagCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressChecks) return;
        ApplyVisibility();
    }

    private async void SelectAllTags_Click(object? sender, RoutedEventArgs e)
    {
        _suppressChecks = true;
        foreach (var item in _filtered) item.IsSelected = true;
        _suppressChecks = false;
        ApplyVisibility();
    }

    private void ClearTags_Click(object? sender, RoutedEventArgs e)
    {
        _suppressChecks = true;
        foreach (var item in _allItems) item.IsSelected = false;
        _suppressChecks = false;
        ApplyVisibility();
    }

    private void SelectFirstTags_Click(object? sender, RoutedEventArgs e)
    {
        _suppressChecks = true;
        for (var i = 0; i < _allItems.Count; i++) _allItems[i].IsSelected = i < 3;
        _suppressChecks = false;
        ApplyVisibility();
    }

    private async void Read_Click(object? sender, RoutedEventArgs e) => await ReadSelectedAsync();

    private async Task ReadSelectedAsync()
    {
        if (_busy) return;
        var selected = SelectedTags();
        if (selected.Count == 0)
        {
            HintText.Text = "Не отмечено ни одного тега.";
            return;
        }

        var missing = selected.Where(t => !_series.ContainsKey(t) || _series[t].Error is not null).ToList();
        if (missing.Count == 0)
        {
            ApplyVisibility();
            HintText.Text = "Все выбранные теги уже загружены.";
            return;
        }

        _busy = true;
        ReadButton.IsEnabled = false;
        HintText.Text = $"Чтение из PI: {missing.Count} тег(ов)…";
        try
        {
            var rangeFrom = _from;
            var rangeTo = _to;
            var result = await Task.Run(() =>
            {
                var reader = PiAccess.TryCreate(_piServer, out var providerLog);
                if (reader is null)
                    return (Loaded: new List<PiSeries>(), Failed: new List<PiSeries>(), Provider: (string?)null, Log: providerLog);
                try
                {
                    var series = PiTrend.Collect(reader, missing, rangeFrom, rangeTo, SamplesPerTag, missing.Count);
                    return (Loaded: series.Where(s => s.Error is null).ToList(), Failed: series.Where(s => s.Error is not null).ToList(),
                        Provider: (string?)reader.ProviderName, Log: providerLog);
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

            foreach (var s in result.Loaded) _series[s.Tag] = s;
            // серия с ошибкой сохраняется временно, чтобы не перечитывать её при каждом переключении
            foreach (var s in result.Failed) _series[s.Tag] = s;

            Chart.SetData(_series.Values.ToList(), _from, _to, selected, resetView: false);
            UpdateTagCount();
            UpdateZoomText();

            var points = result.Loaded.Sum(s => s.Points.Count(p => p.Value.HasValue));
            var text = $"{result.Provider}: загружено тегов {result.Loaded.Count}, точек {points}";
            if (result.Failed.Count > 0)
                text += "   ошибки: " + string.Join("; ", result.Failed.Take(3).Select(s => s.Tag + " — " + s.Error)) +
                        (result.Failed.Count > 3 ? " …" : "");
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

    private void ResetZoom_Click(object? sender, RoutedEventArgs e) => Chart.ResetZoom();

    private async void SaveCsv_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTags().ToList();
        var loaded = selected.Where(t => _series.TryGetValue(t, out var s) && s.Points.Any(p => p.Value.HasValue))
            .Select(t => _series[t]).ToList();
        if (loaded.Count == 0)
        {
            HintText.Text = "Сначала прочитайте значения из PI.";
            return;
        }

        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "trend_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            var rows = new List<IReadOnlyList<string?>>();
            foreach (var series in loaded)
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

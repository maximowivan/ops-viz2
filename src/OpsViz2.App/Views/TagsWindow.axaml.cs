using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Export;
using OpsViz2.Core.Pi;
using OpsViz2.Services;

namespace OpsViz2.Views;

public sealed class TagRow
{
    public string Tag { get; init; } = "";
    public string Time { get; init; } = "";
    public string Chain { get; init; } = "";
    public string Value { get; init; } = "";
    public DateTime? Moment { get; init; }
    public DateTime TimeValue { get; init; }
}

/// <summary>Собранные теги и моменты времени по отмеченным операциям (аналог «Теги»/«Теги2»).</summary>
public partial class TagsWindow : Window
{
    private readonly List<TagSample> _samples;
    private readonly string _piServer;
    private readonly ObservableCollection<TagRow> _rows = new();
    private readonly Dictionary<(string Tag, DateTime Moment), double?> _values = new();
    private bool _busy;

    public TagsWindow()
    {
        InitializeComponent();
        _samples = new List<TagSample>();
        _piServer = "10.1.1.30";
        Grid.ItemsSource = _rows;
    }

    public TagsWindow(List<TagSample> samples, string piServer) : this()
    {
        _samples = samples;
        _piServer = piServer;
        RebuildRows();
    }

    private void RebuildRows()
    {
        _rows.Clear();
        foreach (var sample in _samples)
        {
            var chain = string.Join(" → ", sample.Chain);
            if (sample.Times.Count == 0)
                _rows.Add(new TagRow { Tag = sample.Tag, Time = "", Chain = chain });
            foreach (var time in sample.Times)
                _rows.Add(new TagRow
                {
                    Tag = sample.Tag,
                    Time = time.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture),
                    Chain = chain,
                    TimeValue = time,
                    Moment = time,
                    Value = ValueText(sample.Tag, time)
                });
        }
        HintText.Text = $"Тегов: {_samples.Count}, точек: {_rows.Count}" +
                        (_values.Count > 0 ? $", значений PI: {_values.Count(v => v.Value.HasValue)}" : "");
    }

    private string ValueText(string tag, DateTime time)
    {
        if (!_values.TryGetValue((tag, time), out var value)) return "";
        return value.HasValue ? value.Value.ToString("0.###", CultureInfo.CurrentCulture) : "нет данных";
    }

    private async void ReadPi_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_samples.Count == 0)
        {
            HintText.Text = "Нет тегов: отметьте операции в окне «Все операции».";
            return;
        }

        _busy = true;
        ReadButton.IsEnabled = false;
        HintText.Text = "Чтение значений из PI…";
        try
        {
            var pairs = _samples
                .SelectMany(s => s.Times.Select(t => (s.Tag, Time: t)))
                .Distinct()
                .ToList();

            var result = await Task.Run(() =>
            {
                var reader = PiAccess.TryCreate(_piServer, out var providerLog);
                if (reader is null) return (Values: (Dictionary<(string, DateTime), double?>?)null, Provider: (string?)null, Log: providerLog, Error: (string?)null);
                var values = new Dictionary<(string, DateTime), double?>();
                try
                {
                    foreach (var (tag, time) in pairs)
                    {
                        try
                        {
                            values[(tag, time)] = reader.ReadValueAt(tag, time);
                        }
                        catch (Exception ex)
                        {
                            return (Values: (Dictionary<(string, DateTime), double?>?)null, Provider: (string?)reader.ProviderName, Log: providerLog, Error: (string?)$"{tag}: {ex.GetBaseException().Message}");
                        }
                    }
                    return (Values: (Dictionary<(string, DateTime), double?>?)values, Provider: (string?)reader.ProviderName, Log: providerLog, Error: (string?)null);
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

            _values.Clear();
            foreach (var pair in result.Values!) _values[pair.Key] = pair.Value;
            RebuildRows();
            HintText.Text = $"{result.Provider}: прочитано значений {result.Values!.Count(v => v.Value.HasValue)} из {pairs.Count}";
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

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "tags_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            var rows = _rows.Select(r => (IReadOnlyList<string?>)new string?[] { r.Tag, r.Time, r.Chain, r.Value });
            Csv.Write(path, new[] { "Тег", "Момент времени", "Цепочка", "Значение PI" }, rows);
            HintText.Text = "Сохранено: " + path;
        }
        catch (Exception ex)
        {
            HintText.Text = "Ошибка записи: " + ex.Message;
        }
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var sb = new StringBuilder();
        sb.AppendLine("Тег;Момент времени;Цепочка;Значение PI");
        foreach (var row in _rows)
            sb.Append(Csv.Escape(row.Tag)).Append(';')
              .Append(Csv.Escape(row.Time)).Append(';')
              .Append(Csv.Escape(row.Chain)).Append(';')
              .Append(Csv.Escape(row.Value))
              .AppendLine();
        await clipboard.SetTextAsync(sb.ToString());
        HintText.Text = $"Скопировано строк: {_rows.Count}";
    }
}

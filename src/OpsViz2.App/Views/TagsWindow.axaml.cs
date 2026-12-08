using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Export;
using OpsViz2.Services;

namespace OpsViz2.Views;

public sealed class TagRow
{
    public string Tag { get; init; } = "";
    public string Time { get; init; } = "";
    public string Chain { get; init; } = "";
    public DateTime? Moment { get; init; }
}

/// <summary>Собранные теги и моменты времени по отмеченным операциям (аналог «Теги»/«Теги2»).</summary>
public partial class TagsWindow : Window
{
    private readonly List<TagSample> _samples;
    private readonly ObservableCollection<TagRow> _rows = new();

    public TagsWindow()
    {
        InitializeComponent();
        _samples = new List<TagSample>();
        Grid.ItemsSource = _rows;
    }

    public TagsWindow(List<TagSample> samples) : this()
    {
        _samples = samples;
        foreach (var sample in samples)
        {
            var chain = string.Join(" → ", sample.Chain);
            if (sample.Times.Count == 0)
                _rows.Add(new TagRow { Tag = sample.Tag, Time = "", Chain = chain });
            foreach (var time in sample.Times)
                _rows.Add(new TagRow
                {
                    Tag = sample.Tag,
                    Time = time.ToString("dd.MM.yyyy HH:mm:ss"),
                    Chain = chain,
                    Moment = time
                });
        }

        HintText.Text = $"Тегов: {samples.Count}, точек: {_rows.Count}";
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "tags_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            OperationsCsv.WriteTags(path, _samples);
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
        sb.AppendLine("Тег;Дата;Время");
        foreach (var row in _rows)
        {
            sb.Append(row.Tag).Append(';')
              .Append(row.Moment?.ToString("dd.MM.yyyy") ?? "").Append(';')
              .Append(row.Moment?.ToString("HH:mm:ss") ?? "")
              .AppendLine();
        }
        await clipboard.SetTextAsync(sb.ToString());
        HintText.Text = $"Скопировано строк: {_rows.Count}";
    }
}

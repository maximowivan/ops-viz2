using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Export;
using OpsViz2.Core.Models;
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

/// <summary>Строка главной таблицы отчёта по отмеченным операциям и их тегам.</summary>
public sealed class TagReportDisplay
{
    public string Time { get; init; } = "";
    public string Operation { get; init; } = "";
    public string Side { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Mass { get; init; } = "";
    public string StartValue { get; init; } = "";
    public string EndValue { get; init; } = "";
    public string DeltaValue { get; init; } = "";
    public string MassMinusDelta { get; init; } = "";
    public string Issue { get; init; } = "";
    public bool HasIssue => !string.IsNullOrEmpty(Issue);
}

/// <summary>
/// Разбор по отмеченным операциям. Главная вкладка — по две строки на операцию
/// (тег источника и тег приёмника): масса операции, значения PI на начало/конец,
/// Δ тега, масса − Δ и признак проблемы (нет массы / нулевая масса / расхождение).
/// Вкладка «Связанные теги» — необязательный шаг с цепочками тегов.
/// </summary>
public partial class TagsWindow : Window
{
    private readonly List<TagSample> _samples = new();
    private readonly List<Operation> _marked = new();
    private readonly List<OpTagRow> _mainRows = new();
    private readonly string _piServer = "10.1.1.30";

    private readonly ObservableCollection<TagReportDisplay> _mainDisplay = new();
    private readonly ObservableCollection<TagRow> _chainRows = new();
    private readonly Dictionary<(string Tag, DateTime Moment), double?> _mainValues = new();
    private readonly Dictionary<(string Tag, DateTime Moment), double?> _chainValues = new();

    private bool _busyMain;
    private bool _busyChain;

    public TagsWindow()
    {
        InitializeComponent();
        MainGrid.ItemsSource = _mainDisplay;
        ChainGrid.ItemsSource = _chainRows;
        MainGrid.LoadingRow += OnMainLoadingRow;
    }

    public TagsWindow(List<TagSample> samples, List<Operation> marked, string piServer) : this()
    {
        _samples = samples;
        _marked = marked;
        _piServer = piServer;
        _mainRows = OpTagReport.Build(marked, DateTime.Now);
        RebuildMain();
        RebuildChain();
        HintText.Text = $"Отмеченных операций: {marked.Count}, строк: {_mainRows.Count}" +
                        (marked.Count > 0 ? " — нажмите «Читать значения PI»." : "");
    }

    private static string ValueText(double? value, bool read)
    {
        if (!read) return "";
        return value.HasValue ? Fmt.Number(value.Value) : "нет данных";
    }

    private void RebuildMain()
    {
        _mainDisplay.Clear();
        foreach (var row in _mainRows)
        {
            var startRead = row.HasTag && _mainValues.ContainsKey((row.Tag, row.Start));
            var endRead = row.HasTag && _mainValues.ContainsKey((row.Tag, row.End));
            if (startRead) row.ValueStart = _mainValues[(row.Tag, row.Start)];
            if (endRead) row.ValueEnd = _mainValues[(row.Tag, row.End)];
            row.StartRead = startRead;
            row.EndRead = endRead;

            _mainDisplay.Add(new TagReportDisplay
            {
                Time = row.Operation.Start == DateTime.MinValue ? "?" : row.Operation.Start.ToString("dd.MM.yy HH:mm"),
                Operation = row.Operation.SourceName + " → " + row.Operation.ReceiverName,
                Side = row.Side,
                Tag = row.HasTag ? row.Tag : "— тега нет —",
                Mass = Fmt.Number(row.OperationMass),
                StartValue = ValueText(row.ValueStart, startRead),
                EndValue = ValueText(row.ValueEnd, endRead),
                DeltaValue = row.TagDelta.HasValue ? Fmt.Number(row.TagDelta.Value) : (row.StartRead && row.EndRead && row.HasTag ? "—" : ""),
                MassMinusDelta = row.MassMinusDelta.HasValue ? Fmt.Number(row.MassMinusDelta.Value) : "",
                Issue = row.Issue
            });
        }
    }

    private void OnMainLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is TagReportDisplay row && row.HasIssue)
            e.Row.Background = new SolidColorBrush(Color.Parse("#FDE6E6"));
        else
            e.Row.ClearValue(DataGridRow.BackgroundProperty);
    }

    private async void ReadMain_Click(object? sender, RoutedEventArgs e)
    {
        if (_busyMain) return;
        if (_mainRows.Count == 0)
        {
            HintText.Text = "Нет отмеченных операций: отметьте их в окне «Все операции».";
            return;
        }

        _busyMain = true;
        ReadButton.IsEnabled = false;
        HintText.Text = "Чтение значений PI…";
        try
        {
            var pairs = OpTagReport.RequiredReads(_mainRows).ToArray();
            var result = await ReadFromPiAsync(pairs, _piServer);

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

            _mainValues.Clear();
            foreach (var pair in result.Values!) _mainValues[pair.Key] = pair.Value;
            RebuildMain();
            var read = result.Values!.Count(v => v.Value.HasValue);
            HintText.Text = $"{result.Provider}: прочитано значений {read} из {pairs.Length}";
        }
        catch (Exception ex)
        {
            HintText.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            _busyMain = false;
            ReadButton.IsEnabled = true;
        }
    }

    private static async Task<(Dictionary<(string, DateTime), double?>? Values, string? Provider, string Log, string? Error)>
        ReadFromPiAsync((string Tag, DateTime Moment)[] pairs, string piServer = "10.1.1.30")
    {
        return await Task.Run(() =>
        {
            var reader = PiAccess.TryCreate(piServer, out var providerLog);
            if (reader is null) return (null, (string?)null, providerLog, (string?)null);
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
                        return (null, (string?)reader.ProviderName, providerLog, (string?)$"{tag}: {ex.GetBaseException().Message}");
                    }
                }
                return (values, (string?)reader.ProviderName, providerLog, (string?)null);
            }
            finally
            {
                reader.Dispose();
            }
        });
    }

    // ---------- вкладка «Связанные теги (цепочки)» ----------

    private void RebuildChain()
    {
        _chainRows.Clear();
        foreach (var sample in _samples)
        {
            var chain = string.Join(" → ", sample.Chain);
            if (sample.Times.Count == 0)
                _chainRows.Add(new TagRow { Tag = sample.Tag, Time = "", Chain = chain });
            foreach (var time in sample.Times)
                _chainRows.Add(new TagRow
                {
                    Tag = sample.Tag,
                    Time = time.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture),
                    Chain = chain,
                    TimeValue = time,
                    Moment = time,
                    Value = ChainValueText(sample.Tag, time)
                });
        }
        ChainHintText.Text = $"Тегов: {_samples.Count}, строк: {_chainRows.Count}" +
                             (_chainValues.Count > 0 ? $", значений PI: {_chainValues.Count(v => v.Value.HasValue)}" : "");
    }

    private string ChainValueText(string tag, DateTime time)
    {
        if (!_chainValues.TryGetValue((tag, time), out var value)) return "";
        return value.HasValue ? value.Value.ToString("0.###", CultureInfo.CurrentCulture) : "нет данных";
    }

    private async void ReadChain_Click(object? sender, RoutedEventArgs e)
    {
        if (_busyChain) return;
        if (_samples.Count == 0)
        {
            ChainHintText.Text = "Нет связанных тегов.";
            return;
        }

        _busyChain = true;
        ReadChainButton.IsEnabled = false;
        ChainHintText.Text = "Чтение значений PI…";
        try
        {
            var pairs = _samples
                .SelectMany(s => s.Times.Select(t => (Tag: s.Tag, Moment: t)))
                .Distinct()
                .ToArray();
            var result = await ReadFromPiAsync(pairs, _piServer);
            if (result.Provider is null)
            {
                ChainHintText.Text = "PI недоступен: " + result.Log;
                return;
            }
            if (result.Error is not null)
            {
                ChainHintText.Text = $"{result.Provider}: ошибка — {result.Error}";
                return;
            }

            _chainValues.Clear();
            foreach (var pair in result.Values!) _chainValues[pair.Key] = pair.Value;
            RebuildChain();
            ChainHintText.Text = $"{result.Provider}: прочитано значений {result.Values!.Count(v => v.Value.HasValue)} из {pairs.Length}";
        }
        catch (Exception ex)
        {
            ChainHintText.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            _busyChain = false;
            ReadChainButton.IsEnabled = true;
        }
    }

    // ---------- экспорт / копирование ----------

    private async void ExportMain_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "tags_report_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            Csv.Write(path, MainCsvHeaders, BuildMainCsvRows());
            HintText.Text = "Сохранено: " + path;
        }
        catch (Exception ex)
        {
            HintText.Text = "Ошибка записи: " + ex.Message;
        }
    }

    private async void CopyMain_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join('\t', MainCsvHeaders));
        foreach (var cells in BuildMainCsvRows()) sb.AppendLine(string.Join('\t', cells.Select(c => (c ?? "").Replace('\t', ' '))));
        await clipboard.SetTextAsync(sb.ToString());
        HintText.Text = $"Скопировано строк: {_mainRows.Count}";
    }

    private static readonly string[] MainCsvHeaders =
    {
        "Время операции", "Источник", "Приёмник", "Сторона", "Тег", "Масса стороны",
        "Начало операции", "Конец операции", "Значение на начало", "Значение на конец",
        "Δ тега", "Масса − Δ", "Признак"
    };

    private List<IReadOnlyList<string?>> BuildMainCsvRows()
    {
        var rows = new List<IReadOnlyList<string?>>();
        foreach (var row in _mainRows)
        {
            var op = row.Operation;
            var startRead = row.HasTag && _mainValues.ContainsKey((row.Tag, row.Start));
            var endRead = row.HasTag && _mainValues.ContainsKey((row.Tag, row.End));
            var vs = startRead ? _mainValues[(row.Tag, row.Start)] : null;
            var ve = endRead ? _mainValues[(row.Tag, row.End)] : null;
            var delta = vs.HasValue && ve.HasValue ? ve.Value - vs.Value : (double?)null;
            var massMinusDelta = row.OperationMass.HasValue && delta.HasValue ? row.OperationMass.Value - delta.Value : (double?)null;
            rows.Add(new string?[]
            {
                op.Start == DateTime.MinValue ? "" : op.Start.ToString("dd.MM.yyyy HH:mm"),
                op.SourceName, op.ReceiverName, row.Side, row.HasTag ? row.Tag : "",
                Csv.Number(row.OperationMass),
                Csv.Date(op.Start == DateTime.MinValue ? null : op.Start),
                Csv.Date(row.End),
                ValueForCsv(vs, startRead), ValueForCsv(ve, endRead),
                Csv.Number(delta), Csv.Number(massMinusDelta), row.Issue
            });
        }
        return rows;
    }

    private static string ValueForCsv(double? value, bool read) => !read ? "" : value.HasValue ? Csv.Number(value.Value) : "нет данных";

    private async void ExportChain_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "tags_chain_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            var rows = _chainRows.Select(r => (IReadOnlyList<string?>)new string?[] { r.Tag, r.Time, r.Chain, r.Value });
            Csv.Write(path, new[] { "Тег", "Момент времени", "Цепочка", "Значение PI" }, rows);
            ChainHintText.Text = "Сохранено: " + path;
        }
        catch (Exception ex)
        {
            ChainHintText.Text = "Ошибка записи: " + ex.Message;
        }
    }

    private async void CopyChain_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var sb = new StringBuilder();
        sb.AppendLine("Тег;Момент времени;Цепочка;Значение PI");
        foreach (var row in _chainRows)
            sb.Append(Csv.Escape(row.Tag)).Append(';')
              .Append(Csv.Escape(row.Time)).Append(';')
              .Append(Csv.Escape(row.Chain)).Append(';')
              .Append(Csv.Escape(row.Value))
              .AppendLine();
        await clipboard.SetTextAsync(sb.ToString());
        ChainHintText.Text = $"Скопировано строк: {_chainRows.Count}";
    }
}

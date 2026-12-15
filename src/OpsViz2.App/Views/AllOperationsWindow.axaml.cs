using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using OpsViz2.Controls;
using OpsViz2.Core.Export;
using OpsViz2.Core.Models;
using OpsViz2.Services;
using OpsViz2.ViewModels;

namespace OpsViz2.Views;

/// <summary>
/// Таблица всех операций: фильтр, цветные отметки (как выделение цветом A1 в Excel),
/// сортировка, выгрузка, переход к тегам/аудиту по отмеченным.
/// </summary>
public partial class AllOperationsWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly MainWindow _main;
    private readonly ObservableCollection<Operation> _rows = new();
    private readonly DispatcherTimer _filterTimer;
    private string? _contextCellText;

    public AllOperationsWindow(MainViewModel vm, MainWindow main)
    {
        _vm = vm;
        _main = main;
        InitializeComponent();
        DataContext = _vm;

        foreach (var (name, _) in Palette.Marks) ColorBox.Items.Add(name);
        ColorBox.SelectedIndex = Math.Clamp(_vm.MarkColorIndex, 0, Palette.Marks.Length - 1);

        Grid.ItemsSource = _rows;
        Grid.LoadingRow += OnLoadingRow;
        Grid.KeyDown += Grid_KeyDown;
        Grid.AddHandler(PointerPressedEvent, OnGridPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);

        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            Refresh();
        };
        FilterBox.TextChanged += (_, _) =>
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        };
        OnlyMarkedBox.IsChecked = false;

        _vm.MarksChanged += Refresh;
        Closed += (_, _) =>
        {
            _vm.MarksChanged -= Refresh;
            _filterTimer.Stop();
        };

        Refresh();
    }

    public void Refresh()
    {
        var text = (FilterBox.Text ?? "").Trim();
        var onlyMarked = OnlyMarkedBox.IsChecked == true;

        _rows.Clear();
        foreach (var operation in _vm.Operations)
        {
            if (onlyMarked && !operation.IsMarked) continue;
            if (text.Length > 0 && !Matches(operation, text)) continue;
            _rows.Add(operation);
        }

        var marked = _vm.Operations.Count(o => o.IsMarked);
        CountText.Text = $"Показано: {_rows.Count} / {_vm.Operations.Count}" +
                         (marked > 0 ? $"   Помечено: {marked}" : "");    }

    private static bool Matches(Operation operation, string text) =>
        operation.SearchText.Contains(text, StringComparison.OrdinalIgnoreCase);

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is not Operation operation) return;
        // Подсветку выбранной строки не затираем: фон ставим только для отмеченных,
        // остальным возвращаем значение по теме.
        if (operation.IsMarked && operation.Mark >= 0)
            e.Row.Background = new SolidColorBrush(Palette.Marks[operation.Mark].Color);
        else
            e.Row.ClearValue(DataGridRow.BackgroundProperty);
    }

    private void Grid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.C)
        {
            CopySelectedOperations();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.A)
        {
            Grid.SelectAll();
            e.Handled = true;
        }
    }

    private void OnGridPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        _contextCellText = GridCellCopy.TextUnderPointer(e);
        GridCellCopy.SelectRowUnderPointer(Grid, e);
    }

    private async void CopyCell_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null || _contextCellText is null) return;
        await clipboard.SetTextAsync(_contextCellText);
        HintText.Text = _contextCellText.Length > 60
            ? "Скопирована ячейка: " + _contextCellText[..60] + "…"
            : "Скопирована ячейка: " + _contextCellText;
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e) => Grid.SelectAll();

    private async void CopySelected_Click(object? sender, RoutedEventArgs e) => await CopySelectedOperations();

    private async Task CopySelectedOperations()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;

        var selected = Grid.SelectedItems.OfType<Operation>().ToList();
        if (selected.Count == 0)
        {
            HintText.Text = "Ничего не выделено: клик по строке, Ctrl+клик или Ctrl+A.";
            return;
        }

        await clipboard.SetTextAsync(BuildTabSeparated(selected));
        HintText.Text = $"Скопировано строк: {selected.Count}";
    }

    private static string BuildTabSeparated(IReadOnlyList<Operation> operations)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join('\t', OperationsCsv.Headers));
        foreach (var operation in operations)
            sb.AppendLine(string.Join('\t',
                Clean(operation.SourceName), Clean(operation.ReceiverName),
                operation.Start.ToString("dd.MM.yyyy HH:mm"), operation.End?.ToString("dd.MM.yyyy HH:mm") ?? "",
                Clean(operation.SourceProduct), Clean(operation.ReceiverProduct),
                operation.SourceMass?.ToString("0.###") ?? "", operation.ReceiverMass?.ToString("0.###") ?? "",
                Clean(operation.Uid), Clean(operation.SourceTag), Clean(operation.ReceiverTag),
                operation.ManualSourceMass?.ToString("0.###") ?? "", operation.ManualReceiverMass?.ToString("0.###") ?? "",
                Clean(operation.ShiftMasses)));
        return sb.ToString();
    }

    private void FilterChanged(object? sender, RoutedEventArgs e) => Refresh();

    private void Mark_Click(object? sender, RoutedEventArgs e)
    {
        var colorIndex = Math.Max(0, ColorBox.SelectedIndex);
        _vm.MarkColorIndex = colorIndex;
        var selected = Grid.SelectedItems.OfType<Operation>().ToList();
        if (selected.Count == 0)
        {
            HintText.Text = "Выберите строки (Ctrl/Shift — несколько).";
            return;
        }
        _vm.ApplyMark(selected, colorIndex);
        HintText.Text = $"Помечено: {selected.Count}";
        Refresh();
    }

    private void Unmark_Click(object? sender, RoutedEventArgs e)
    {
        var selected = Grid.SelectedItems.OfType<Operation>().ToList();
        foreach (var operation in selected) operation.Mark = -1;
        _vm.NotifyMarksChanged();
        Refresh();
    }

    private void ClearMarks_Click(object? sender, RoutedEventArgs e)
    {
        _vm.ClearMarks();
        Refresh();
    }

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "ops_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            OperationsCsv.Write(path, _rows);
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
        sb.AppendLine(string.Join('\t', OperationsCsv.Headers));
        foreach (var operation in _rows)
            sb.AppendLine(string.Join('\t',
                Clean(operation.SourceName), Clean(operation.ReceiverName),
                operation.Start.ToString("dd.MM.yyyy HH:mm"), operation.End?.ToString("dd.MM.yyyy HH:mm") ?? "",
                Clean(operation.SourceProduct), Clean(operation.ReceiverProduct),
                operation.SourceMass?.ToString("0.###") ?? "", operation.ReceiverMass?.ToString("0.###") ?? "",
                operation.Uid, operation.SourceTag, operation.ReceiverTag,
                operation.ManualSourceMass?.ToString("0.###") ?? "", operation.ManualReceiverMass?.ToString("0.###") ?? "",
                Clean(operation.ShiftMasses)));
        await clipboard.SetTextAsync(sb.ToString());
        HintText.Text = $"Скопировано строк: {_rows.Count}";
    }

    private static string Clean(string? value) => (value ?? "").Replace('\t', ' ');

    private void Tags_Click(object? sender, RoutedEventArgs e) => _main.ShowTagsWindow();

    private async void Audit_Click(object? sender, RoutedEventArgs e) => await _main.ShowAuditWindowAsync();

    private void Trend_Click(object? sender, RoutedEventArgs e) => _main.ShowTrendWindow();
}

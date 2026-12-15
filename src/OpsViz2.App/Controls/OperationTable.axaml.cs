using System.Collections;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpsViz2.Core.Models;

namespace OpsViz2.Controls;

/// <summary>
/// Компактная таблица операций для правой панели: колонки как в большой таблице,
/// сортировка, изменение ширины столбцов, выделение, копирование (ячейка/строки, Ctrl+C, меню).
/// </summary>
public partial class OperationTable : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<OperationTable, IEnumerable?>(nameof(ItemsSource));

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    private string? _contextCellText;

    public OperationTable()
    {
        InitializeComponent();
        Grid.LoadingRow += OnLoadingRow;
        Grid.KeyDown += OnGridKeyDown;
        Grid.AddHandler(PointerPressedEvent, OnGridPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        Grid.ContextMenu = BuildContextMenu();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
            Grid.ItemsSource = ItemsSource;
    }

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is not Operation operation) return;
        if (operation.IsMarked && operation.Mark >= 0)
            e.Row.Background = new SolidColorBrush(Palette.Marks[operation.Mark].Color);
        else
            e.Row.ClearValue(DataGridRow.BackgroundProperty);
    }

    private void OnGridPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        _contextCellText = GridCellCopy.TextUnderPointer(e);
        GridCellCopy.SelectRowUnderPointer(Grid, e);
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.C)
        {
            _ = CopySelectedAsync();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.A)
        {
            Grid.SelectAll();
            e.Handled = true;
        }
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();

        var copyCell = new MenuItem { Header = "Копировать ячейку" };
        copyCell.Click += async (_, _) => await CopyCellAsync();
        menu.Items.Add(copyCell);
        menu.Items.Add(new Separator());

        var copy = new MenuItem { Header = "Копировать выделенные строки (для Excel)" };
        copy.Click += async (_, _) => await CopySelectedAsync();
        var selectAll = new MenuItem { Header = "Выделить всё (Ctrl+A)" };
        selectAll.Click += (_, _) => Grid.SelectAll();
        menu.Items.Add(copy);
        menu.Items.Add(selectAll);
        return menu;
    }

    private async Task CopyCellAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null || _contextCellText is null) return;
        await clipboard.SetTextAsync(_contextCellText);
    }

    private async Task CopySelectedAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var operations = Grid.SelectedItems.OfType<Operation>().ToList();
        if (operations.Count == 0) return;

        var sb = new StringBuilder();
        sb.AppendLine("Источник\tПриемник\tНачало\tКонец\tПродукт ист.\tПродукт при.\tМасса ист.\tМасса при.\tТег ист.\tТег при.\tUID");
        foreach (var operation in operations)
        {
            sb.AppendLine(string.Join('\t',
                operation.SourceName, operation.ReceiverName,
                operation.Start == DateTime.MinValue ? "" : operation.Start.ToString("dd.MM.yyyy HH:mm"),
                operation.End?.ToString("dd.MM.yyyy HH:mm") ?? "",
                operation.SourceProduct ?? "", operation.ReceiverProduct ?? "",
                operation.SourceMass?.ToString("0.###") ?? "", operation.ReceiverMass?.ToString("0.###") ?? "",
                operation.SourceTag ?? "", operation.ReceiverTag ?? "", operation.Uid ?? ""));
        }
        await clipboard.SetTextAsync(sb.ToString());
    }
}

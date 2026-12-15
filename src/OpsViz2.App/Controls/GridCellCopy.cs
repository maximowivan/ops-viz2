using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace OpsViz2.Controls;

/// <summary>Копирование текста конкретной ячейки DataGrid (правый клик по ячейке).</summary>
public static class GridCellCopy
{
    /// <summary>Текст ячейки под курсором (первый непустой TextBlock внутри DataGridCell).</summary>
    public static string? TextUnderPointer(PointerPressedEventArgs e)
    {
        var source = e.Source as Visual;
        var cell = source?.FindAncestorOfType<DataGridCell>();
        if (cell is null) return null;

        var text = cell.GetVisualDescendants()
            .OfType<TextBlock>()
            .Select(t => t.Text)
            .FirstOrDefault(t => !string.IsNullOrEmpty(t));
        return text ?? "";
    }

    public static DataGridRow? RowUnderPointer(PointerPressedEventArgs e)
    {
        var source = e.Source as Visual;
        return source?.FindAncestorOfType<DataGridRow>();
    }

    /// <summary>Правый клик по строке: если она не выделена — выделить её (как в Excel).</summary>
    public static void SelectRowUnderPointer(DataGrid grid, PointerPressedEventArgs e)
    {
        var row = RowUnderPointer(e);
        if (row?.DataContext is null) return;
        if (grid.SelectedItems.Contains(row.DataContext)) return;
        grid.SelectedItems.Clear();
        grid.SelectedItems.Add(row.DataContext);
    }
}

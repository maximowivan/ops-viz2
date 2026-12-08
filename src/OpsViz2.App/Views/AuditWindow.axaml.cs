using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Export;
using OpsViz2.Core.Import;
using OpsViz2.Services;

namespace OpsViz2.Views;

/// <summary>История изменений отмеченных операций (таблица oms.Audit).</summary>
public partial class AuditWindow : Window
{
    private readonly ObservableCollection<AuditEntry> _rows = new();

    public AuditWindow()
    {
        InitializeComponent();
        Grid.ItemsSource = _rows;
    }

    public void SetLoading()
    {
        _rows.Clear();
        HintText.Text = "Загрузка из oms.Audit…";
    }

    public void SetEntries(List<AuditEntry> entries)
    {
        _rows.Clear();
        foreach (var entry in entries) _rows.Add(entry);
        HintText.Text = entries.Count == 0
            ? "Записей нет: по этим операциям изменений не было (или нет прав на oms.Audit)."
            : $"Записей: {entries.Count}";
    }

    public void SetError(string message)
    {
        _rows.Clear();
        HintText.Text = "Ошибка: " + message;
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Dialogs.PickCsvSaveAsync(TopLevel.GetTopLevel(this), "audit_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".csv");
        if (path is null) return;
        try
        {
            OperationsCsv.WriteAudit(path, _rows);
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
        sb.AppendLine("TransferId\tActionTime\tActionType\tUserName\tObjectId\tChangeset");
        foreach (var row in _rows)
        {
            sb.Append(row.TransferId).Append('\t')
              .Append(row.ActionTime?.ToString("dd.MM.yyyy HH:mm:ss") ?? "").Append('\t')
              .Append(row.ActionType).Append('\t')
              .Append(row.UserName).Append('\t')
              .Append(row.ObjectId).Append('\t')
              .Append((row.Changeset ?? "").Replace('\t', ' '))
              .AppendLine();
        }
        await clipboard.SetTextAsync(sb.ToString());
        HintText.Text = $"Скопировано строк: {_rows.Count}";
    }
}

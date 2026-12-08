using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace OpsViz2.Services;

/// <summary>Диалоги выбора файлов (Avalonia StorageProvider) — общие для всех окон.</summary>
public static class Dialogs
{
    private static readonly FilePickerFileType DataFileType = new("Выгрузка операций")
    {
        Patterns = new[] { "*.xlsx", "*.xlsm", "*.xls", "*.csv" }
    };

    public static async Task<string?> PickOperationsFileAsync(TopLevel? top)
    {
        if (top is null) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Открыть выгрузку операций",
            AllowMultiple = false,
            FileTypeFilter = new[] { DataFileType, FilePickerFileTypes.All }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> PickCsvSaveAsync(TopLevel? top, string suggestedName)
    {
        if (top is null) return null;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить CSV",
            SuggestedFileName = suggestedName,
            DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } }
        });
        return file?.TryGetLocalPath();
    }
}

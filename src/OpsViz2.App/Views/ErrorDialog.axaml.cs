using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Config;

namespace OpsViz2.Views;

/// <summary>Окно подробной ошибки: текст можно выделить, скопировать и прислать.</summary>
public partial class ErrorDialog : Window
{
    public ErrorDialog()
    {
        InitializeComponent();
    }

    public void SetContent(string title, string details)
    {
        TitleText.Text = title;
        DetailsBox.Text = details;
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync((TitleText.Text ?? "") + Environment.NewLine + Environment.NewLine + (DetailsBox.Text ?? ""));
    }

    private void OpenLogs_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", AppSettings.DataDirectory);
        }
        catch
        {
            // не критично
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

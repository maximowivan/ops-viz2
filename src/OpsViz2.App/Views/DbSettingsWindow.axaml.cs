using Avalonia.Controls;
using Avalonia.Interactivity;
using OpsViz2.Core.Config;
using OpsViz2.Core.Import;
using OpsViz2.ViewModels;

namespace OpsViz2.Views;

/// <summary>Настройка строки подключения к I-OMS и проверка её обоими провайдерами.</summary>
public partial class DbSettingsWindow : Window
{
    private readonly MainViewModel _vm;

    public DbSettingsWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        CsBox.Text = _vm.EffectiveConnectionString;

        var sqlOverride = Path.Combine(AppSettings.DataDirectory, "sql.txt");
        HintText.Text = File.Exists(sqlOverride)
            ? "Внимание: сейчас действует sql.txt — он перекрывает строку, сохранённую в приложении. Удалите его, если хотите управлять строкой здесь."
            : "Папка настроек: " + AppSettings.DataDirectory;
    }

    private async void Test_Click(object? sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        ResultBox.Text = "Проверяем подключение…";
        try
        {
            ResultBox.Text = await _vm.TestConnectionsAsync(CsBox.Text ?? "");
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        _vm.SaveConnectionString(CsBox.Text);
        ResultBox.Text = "Сохранено. Строка, которая будет использоваться:"
                         + Environment.NewLine + _vm.EffectiveConnectionString;
    }

    private void Reset_Click(object? sender, RoutedEventArgs e)
    {
        CsBox.Text = SqlTransferLoader.DefaultConnectionString;
        _vm.SaveConnectionString(null);
        ResultBox.Text = "Вернули значение по умолчанию:" + Environment.NewLine + _vm.EffectiveConnectionString;
    }

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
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

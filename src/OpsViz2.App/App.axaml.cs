using System.Text;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OpsViz2.Views;

namespace OpsViz2;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        WriteStartupLog();

        // Падения не должны терять загруженные данные молча: пишем в crash.log.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("Unhandled", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("UnobservedTask", e.Exception);
            e.SetObserved();
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Короткая запись о запуске: версия, ОС, пути — помогает разбирать проблему на рабочей машине.</summary>
    private static void WriteStartupLog()
    {
        try
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString() ?? "?";
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} start v{version} os={Environment.OSVersion} " +
                       $"runtime={Environment.Version} exe={Environment.ProcessPath} " +
                       $"appdata={Core.Config.AppSettings.DataDirectory}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(Core.Config.AppSettings.DataDirectory, "startup.log"),
                text, new UTF8Encoding(false));
        }
        catch
        {
            // журнал не критичен
        }
    }

    private static void LogCrash(string kind, Exception? exception)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OpsViz2", "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {kind}: {exception}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch
        {
            // Логирование не должно само ронять приложение.
        }
    }
}

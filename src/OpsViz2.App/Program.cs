using Avalonia;

namespace OpsViz2;

internal static class Program
{
    // Avalonia configuration, не удалять: используется и дизайнером.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Software } })
            .LogToTrace();

    [STAThread]
    public static int Main(string[] args)
    {
        // Самопроверка без окна: загрузить файл, построить схему, посчитать
        // расхождения и теги, записать отчет. Нужна для проверки на реальных данных.
        if (args.Length >= 2 && args[0] == "--selftest")
            return SelfTest.Run(args[1], args.Length >= 3 ? args[2] : null);

        // Диагностика рабочей машины: ОС, папка настроек, обе попытки подключения
        // к базе, чтение последнего файла. Пишет отчёт и открывает папку с ним.
        if (args.Length >= 1 && args[0] == "--diagnose")
            return Diagnostics.Run(args.Length >= 2 ? args[1] : null);

        // Тест чтения одного тега из PI: OpsViz2.exe --pitest <тег> [отчёт] [серверPI]
        if (args.Length >= 2 && args[0] == "--pitest")
            return PiTest.Run(args[1], args.Length >= 3 ? args[2] : null, args.Length >= 4 ? args[3] : null);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }
}

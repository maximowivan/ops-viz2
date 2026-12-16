using System.Text;
using OpsViz2.Core.Config;
using OpsViz2.Core.Pi;

namespace OpsViz2;

/// <summary>
/// Проверка чтения одного тега из PI каждым провайдером (AF SDK и PI SDK COM)
/// с подробностями. Запуск: OpsViz2.exe --pitest &lt;тег&gt; [файл-отчета] [серверPI]
/// </summary>
internal static class PiTest
{
    public static int Run(string tag, string? outputPath, string? serverName)
    {
        var settings = AppSettings.Load();
        var server = string.IsNullOrWhiteSpace(serverName) ? settings.PiServer : serverName!;
        var sb = new StringBuilder();
        sb.AppendLine("OpsViz 2 — тест чтения PI");
        sb.AppendLine("Версия программы: " + (typeof(PiTest).Assembly.GetName().Version));
        sb.AppendLine("ОС: " + Environment.OSVersion + ", 64-bit процесс: " + Environment.Is64BitProcess);
        sb.AppendLine();

        try
        {
            sb.Append(PiAccess.TestRead(server, tag, DateTime.Now));
        }
        catch (Exception ex)
        {
            sb.AppendLine("ОБЩАЯ ОШИБКА: " + ex);
        }

        var target = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(AppSettings.DataDirectory, "pitest.txt")
            : outputPath!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            File.WriteAllText(target, sb.ToString(), new UTF8Encoding(true));
        }
        catch
        {
            try
            {
                target = Path.Combine(Path.GetTempPath(), "OpsViz2-pitest.txt");
                File.WriteAllText(target, sb.ToString(), new UTF8Encoding(true));
            }
            catch
            {
                return 2;
            }
        }

        try
        {
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + target + "\"");
        }
        catch
        {
            // не критично
        }
        return 0;
    }
}

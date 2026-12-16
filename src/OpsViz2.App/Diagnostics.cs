using System.Text;
using Microsoft.Win32;
using OpsViz2.Core.Config;
using OpsViz2.Core.Graph;
using OpsViz2.Core.Import;

namespace OpsViz2;

/// <summary>
/// Диагностика для рабочей машины: версия ОС и программы, права на папку настроек,
/// строка подключения, обе попытки подключения к БД (SqlClient и OLE DB),
/// чтение последнего Excel-файла и построение схемы. Запуск:
/// OpsViz2.exe --diagnose [файл-отчета]
/// </summary>
internal static class Diagnostics
{
    public static int Run(string? outputPath)
    {
        var report = new StringBuilder();
        var code = 0;
        try
        {
            var version = typeof(Diagnostics).Assembly.GetName().Version?.ToString() ?? "?";
            report.AppendLine("OpsViz 2 — диагностика");
            report.AppendLine("Версия программы: " + version);
            report.AppendLine("ОС: " + Environment.OSVersion);
            report.AppendLine("64-bit OS: " + Environment.Is64BitOperatingSystem + ", процесс 64-bit: " + Environment.Is64BitProcess);
            report.AppendLine("Текущая культура: " + System.Globalization.CultureInfo.CurrentCulture.Name);
            report.AppendLine(".NET: " + Environment.Version);
            report.AppendLine("Exe: " + Environment.ProcessPath);
            report.AppendLine("Папка настроек: " + AppSettings.DataDirectory);

            var settingsPath = AppSettings.SettingsPath;
            report.AppendLine("settings.json: " + (File.Exists(settingsPath) ? settingsPath : "нет"));
            var sqlOverride = Path.Combine(AppSettings.DataDirectory, "sql.txt");
            report.AppendLine("sql.txt (override): " + (File.Exists(sqlOverride) ? File.ReadAllText(sqlOverride).Trim() : "нет"));

            TryWriteProbe(AppSettings.DataDirectory, report);

            var settings = AppSettings.Load();
            var connectionString = settings.ResolveConnectionString();
            report.AppendLine("Строка подключения (эффективная): " + MaskPassword(connectionString));

            TestProvider("SqlClient", connectionString, report, () =>
            {
                SqlTransferLoader.TestConnection(connectionString);
                return SqlTransferLoader.QueryServerVersion(connectionString);
            });
            TestProvider("OLE DB (SQLOLEDB)", connectionString, report, () =>
            {
                OleDbTransferLoader.TestConnection(connectionString);
                return OleDbTransferLoader.QueryServerVersion(connectionString);
            });

            var lastFile = settings.LastFilePath;
            report.AppendLine();
            ProbePi(report);
            report.AppendLine();
            report.AppendLine("Проверка провайдеров PI (сервер " + settings.PiServer + "):");
            try
            {
                report.Append(Core.Pi.PiAccess.Probe(settings.PiServer));
            }
            catch (Exception ex)
            {
                report.AppendLine("  ошибка проверки: " + ex.GetBaseException().Message);
            }
            report.AppendLine();
            report.AppendLine("Последний файл: " + (string.IsNullOrWhiteSpace(lastFile) ? "нет" : lastFile));
            if (!string.IsNullOrWhiteSpace(lastFile) && File.Exists(lastFile))
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var operations = ExcelOperationsReader.Read(lastFile);
                    report.AppendLine($"  прочитано операций: {operations.Count} за {watch.ElapsedMilliseconds} мс");
                    var graph = FlowGraph.Build(operations, new GraphOptions());
                    report.AppendLine($"  схема: узлов {graph.Nodes.Count}, связей {graph.Edges.Count}, " +
                                      $"без времени начала: {operations.Count(o => o.Start == DateTime.MinValue)}");
                    report.AppendLine("  чтение файла: OK");
                }
                catch (Exception ex)
                {
                    report.AppendLine("  чтение файла: ОШИБКА: " + ex);
                    code = 3;
                }
            }

            report.AppendLine();
            report.AppendLine("РЕЗУЛЬТАТ: отчёт сформирован");
        }
        catch (Exception ex)
        {
            report.AppendLine("ОШИБКА диагностики: " + ex);
            code = 1;
        }

        var target = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(AppSettings.DataDirectory, "diagnose.txt")
            : outputPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            File.WriteAllText(target, report.ToString(), new UTF8Encoding(true));
        }
        catch
        {
            try
            {
                target = Path.Combine(Path.GetTempPath(), "OpsViz2-diagnose.txt");
                File.WriteAllText(target, report.ToString(), new UTF8Encoding(true));
            }
            catch
            {
                return 2;
            }
        }

        // Открываем папку с отчетом, чтобы его было легко найти.
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + target + "\"");
        }
        catch
        {
            // не критично
        }

        return code;
    }

    private static void TestProvider(string name, string connectionString, StringBuilder report, Func<string> test)
    {
        report.AppendLine();
        report.AppendLine($"Подключение через {name}:");
        try
        {
            var version = test();
            report.AppendLine("  OK");
            report.AppendLine("  " + version.Replace(Environment.NewLine, " ").Trim());
        }
        catch (Exception ex)
        {
            report.AppendLine("  ОШИБКА: " + ex.GetBaseException().Message);
            report.AppendLine("  тип: " + ex.GetBaseException().GetType().FullName);
            if (ex is TypeInitializationException && ex.InnerException is not null)
                report.AppendLine("  внутренняя: " + ex.InnerException.GetBaseException().Message);
        }
    }

    private static void TryWriteProbe(string directory, StringBuilder report)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            report.AppendLine("Запись в папку настроек: OK");
        }
        catch (Exception ex)
        {
            report.AppendLine("Запись в папку настроек: ОШИБКА: " + ex.GetBaseException().Message);
        }
    }

    private static string MaskPassword(string connectionString) => System.Text.RegularExpressions.Regex.Replace(
        connectionString,
        @"(Password|Pwd)\s*=\s*[^;]*",
        "$1=***",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // ---------- компоненты PI: от них зависит, можно ли читать значения/тренд/схемы ----------

    private static void ProbePi(StringBuilder report)
    {
        report.AppendLine("Компоненты PI на машине (для значений/тренда/мнемосхем):");

        foreach (var progId in new[]
                 {
                     "PISDK.PISDK", "PISDK.Server", "PBDCtrl.PbdCtrl", "ProcessBook.Application",
                     "PIOLEDB", "PIOLEDB.1", "PI.OLEDB", "PILink.PILink"
                 })
        {
            var k32 = RegKeyExists(RegistryHive.ClassesRoot, RegistryView.Registry32, progId);
            var k64 = RegKeyExists(RegistryHive.ClassesRoot, RegistryView.Registry64, progId);
            report.AppendLine($"  COM {progId}: {(k32 || k64 ? $"есть (32bit={k32}, 64bit={k64})" : "нет")}");
        }

        foreach (var key in new[] { @"SOFTWARE\PIPC", @"SOFTWARE\OSIsoft", @"SOFTWARE\WOW6432Node\PIPC", @"SOFTWARE\WOW6432Node\OSIsoft" })
        {
            var exists = RegKeyExists(RegistryHive.LocalMachine, RegistryView.Registry64, key);
            report.AppendLine($"  реестр HKLM\\{key}: {(exists ? "есть" : "нет")}");
        }

        var programRoots = new[]
        {
            @"C:\Program Files (x86)\PIPC", @"C:\Program Files\PIPC",
            @"C:\Program Files (x86)\OSIsoft", @"C:\Program Files\OSIsoft"
        };
        foreach (var root in programRoots)
        {
            report.AppendLine($"  папка {root}: {(Directory.Exists(root) ? "есть" : "нет")}");
            if (!Directory.Exists(root)) continue;
            foreach (var pattern in new[] { "PISDK.dll", "ProcBook.exe", "PILink*.dll", "OSIsoft.AFSDK.dll", "pbdctrl.ocx", "PIOLEDB*.dll" })
            {
                var found = FindFiles(root, pattern, 4, 3);
                if (found.Count > 0)
                    report.AppendLine($"    {pattern}: " + string.Join("; ", found));
            }
        }

        var gac = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"Microsoft.NET\assembly\GAC_MSIL\OSIsoft.AFSDK");
        report.AppendLine($"  AF SDK в GAC (OSIsoft.AFSDK): {(Directory.Exists(gac) ? "есть" : "нет")}");

        // что лежит рядом с OSIsoft.AFSDK.dll (от этого зависит загрузка зависимостей в .NET 8)
        foreach (var root in programRoots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var afs in FindFiles(root, "OSIsoft.AFSDK.dll", 4, 2))
            {
                try
                {
                    var dir = Path.GetDirectoryName(afs)!;
                    var files = Directory.EnumerateFiles(dir, "*.dll").Select(Path.GetFileName).Take(15);
                    report.AppendLine($"    рядом с AF SDK ({dir}): " + string.Join(", ", files));
                }
                catch
                {
                    // не критично
                }
            }
        }

        var shareTask = Task.Run(() => Directory.Exists(@"\\piweb\PIAV"));
        if (shareTask.Wait(4000))
            report.AppendLine($"  сетевой ресурс \\\\piweb\\PIAV: {(shareTask.Result ? "доступен" : "НЕ доступен")}");
        else
            report.AppendLine("  сетевой ресурс \\\\piweb\\PIAV: нет ответа за 4 с");
    }

    private static bool RegKeyExists(RegistryHive hive, RegistryView view, string path)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(path);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> FindFiles(string root, string pattern, int maxDepth, int take)
    {
        var result = new List<string>();
        try
        {
            var pending = new Queue<(string Dir, int Depth)>();
            pending.Enqueue((root, 0));
            while (pending.Count > 0 && result.Count < take)
            {
                var (dir, depth) = pending.Dequeue();
                foreach (var file in Directory.EnumerateFiles(dir, pattern))
                {
                    result.Add(file);
                    if (result.Count >= take) break;
                }
                if (depth >= maxDepth) continue;
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    pending.Enqueue((sub, depth + 1));
            }
        }
        catch
        {
            // недоступная папка — не критично
        }
        return result;
    }
}

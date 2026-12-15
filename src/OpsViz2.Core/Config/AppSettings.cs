using System.Text;
using System.Text.Json;

namespace OpsViz2.Core.Config;

/// <summary>
/// Настройки приложения: допуск, вид, скрытые объекты, строка подключения.
/// Лежат в %AppData%\OpsViz2\settings.json и переживают обновление программы.
/// </summary>
public sealed class AppSettings
{
    public double DivergenceThresholdPct { get; set; } = 5;
    public bool GroupParallel { get; set; }
    public bool ShowLabels { get; set; } = true;
    public bool ChainHighlight { get; set; } = true;

    /// <summary>Строка подключения (null — использовать проверенную по умолчанию).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Сервер PI для чтения значений (как Servers("10.1.1.30") в макросе Excel).</summary>
    public string PiServer { get; set; } = "10.1.1.30";

    public string? LastFilePath { get; set; }
    public List<string> HiddenObjects { get; set; } = new();

    public static string DataDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OpsViz2");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings is not null) return settings;
            }
        }
        catch
        {
            // Битый файл настроек не должен мешать запуску: работаем на значениях по умолчанию.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, JsonOptions), new UTF8Encoding(false));
        }
        catch
        {
            // Настройки не критичны для работы — ошибку записи игнорируем.
        }
    }

    /// <summary>
    /// Итоговая строка подключения: файл sql.txt (если его положили рядом
    /// с настройками) → строка из настроек → проверенная по умолчанию.
    /// </summary>
    public string ResolveConnectionString()
    {
        var overridePath = Path.Combine(DataDirectory, "sql.txt");
        try
        {
            if (File.Exists(overridePath))
            {
                var text = File.ReadAllText(overridePath).Trim();
                if (text.Length > 0)
                    return Import.SqlTransferLoader.NormalizeConnectionString(text);
            }
        }
        catch
        {
            // Нет доступа к файлу — идем дальше по цепочке.
        }

        return string.IsNullOrWhiteSpace(ConnectionString)
            ? Import.SqlTransferLoader.DefaultConnectionString
            : Import.SqlTransferLoader.NormalizeConnectionString(ConnectionString);
    }
}

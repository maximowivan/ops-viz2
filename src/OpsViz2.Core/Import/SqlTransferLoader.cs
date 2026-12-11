using System.Text;
using Microsoft.Data.SqlClient;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Import;

/// <summary>Обе попытки подключения не удались; в тексте — причины каждой.</summary>
public sealed class DatabaseLoadException : Exception
{
    public IReadOnlyList<string> Attempts { get; }

    public DatabaseLoadException(IReadOnlyList<string> attempts)
        : base("Не удалось загрузить операции из базы:" + Environment.NewLine + string.Join(Environment.NewLine, attempts))
    {
        Attempts = attempts;
    }
}

/// <summary>
/// Прямая выгрузка операций из I-OMS (iomsdb, oms.Transfer). Только SELECT.
/// Сначала пробуем SqlClient (Microsoft.Data.SqlClient), при ошибке — OLE DB
/// с провайдером SQLOLEDB: он стоит на рабочих машинах вместе с Excel и
/// переживает старые настройки TLS/сертификата, на которых спотыкается SqlClient.
/// </summary>
public static class SqlTransferLoader
{
    public const int CommandTimeoutSec = 200;

    /// <summary>
    /// Проверенная на предприятии строка. Encrypt=False/TrustServerCertificate —
    /// обязательны для старого SQL Server (иначе Microsoft.Data.SqlClient падает
    /// на самоподписанном сертификате при Encrypt=True по умолчанию).
    /// </summary>
    public const string DefaultConnectionString =
        "Data Source=PISQL3;Initial Catalog=iomsdb;Integrated Security=SSPI;Encrypt=False;TrustServerCertificate=True";

    public static void TestConnection(string connectionString)
    {
        using var connection = new SqlConnection(NormalizeConnectionString(connectionString));
        connection.Open();
    }

    /// <summary>Версия сервера через SqlClient (для диагностики).</summary>
    public static string QueryServerVersion(string connectionString)
    {
        using var connection = new SqlConnection(NormalizeConnectionString(connectionString));
        connection.Open();
        using var command = new SqlCommand("SELECT @@VERSION", connection) { CommandTimeout = 30 };
        return Convert.ToString(command.ExecuteScalar()) ?? "";
    }

    /// <summary>Проверка через OLE DB (SQLOLEDB) — второй путь подключения.</summary>
    public static void TestOleDbConnection(string connectionString) => OleDbTransferLoader.TestConnection(connectionString);

    /// <summary>
    /// Excel хранит OLEDB-строку «Provider=SQLOLEDB;...». Provider убираем,
    /// а для совместимости со старым сервером добавляем Encrypt=False и
    /// TrustServerCertificate=True, если их нет в строке явно.
    /// </summary>
    public static string NormalizeConnectionString(string? raw)
    {
        var text = (raw ?? "").Trim();

        var provider = text.IndexOf("Provider=", StringComparison.OrdinalIgnoreCase);
        if (provider >= 0)
        {
            var end = text.IndexOf(';', provider);
            text = (end >= 0 ? text[..provider] + text[(end + 1)..] : text[..provider]).TrimStart(' ', ';').Trim();
        }

        if (text.Length == 0) return DefaultConnectionString;

        if (!HasKey(text, "Encrypt")) text = text.TrimEnd(';') + ";Encrypt=False";
        if (!HasKey(text, "TrustServerCertificate")) text = text.TrimEnd(';') + ";TrustServerCertificate=True";
        return text;
    }

    private static bool HasKey(string connectionString, string key) =>
        connectionString.Split(';')
            .Select(part => part.Trim())
            .Any(part => part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));

    public static List<Operation> Load(DateRange range, string connectionString, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeConnectionString(connectionString);
        var attempts = new List<string>();
        try
        {
            return LoadViaSqlClient(range, normalized, cancellationToken);
        }
        catch (Exception ex)
        {
            attempts.Add("1) SqlClient: " + Flatten(ex));
        }

        try
        {
            return OleDbTransferLoader.Load(range, normalized, cancellationToken);
        }
        catch (Exception ex)
        {
            attempts.Add("2) OLE DB (SQLOLEDB): " + Flatten(ex));
        }

        throw new DatabaseLoadException(attempts);
    }

    private static string Flatten(Exception ex) => ex.GetBaseException().Message.Replace(Environment.NewLine, " ").Trim();

    private static List<Operation> LoadViaSqlClient(DateRange range, string connectionString, CancellationToken cancellationToken)
    {
        var list = new List<Operation>();
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(TransferQuery.Sql, connection) { CommandTimeout = CommandTimeoutSec };
        command.Parameters.Add(new SqlParameter("@startTime", System.Data.SqlDbType.DateTime) { Value = range.From });
        command.Parameters.Add(new SqlParameter("@endTime", System.Data.SqlDbType.DateTime) { Value = range.To });
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operation = TransferQuery.Map(reader);
            if (operation is not null) list.Add(operation);
        }
        return list;
    }

    /// <summary>Строка подключения для OLE DB из обычной (SqlClient) строки.</summary>
    public static string BuildOleDbConnectionString(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(NormalizeConnectionString(connectionString));
        var sb = new StringBuilder("Provider=SQLOLEDB;");
        if (!string.IsNullOrWhiteSpace(builder.DataSource)) sb.Append("Data Source=").Append(builder.DataSource).Append(';');
        if (!string.IsNullOrWhiteSpace(builder.InitialCatalog)) sb.Append("Initial Catalog=").Append(builder.InitialCatalog).Append(';');
        if (builder.IntegratedSecurity)
        {
            sb.Append("Integrated Security=SSPI;");
        }
        else if (!string.IsNullOrWhiteSpace(builder.UserID))
        {
            sb.Append("User ID=").Append(builder.UserID).Append(';');
            sb.Append("Password=").Append(builder.Password).Append(';');
        }
        sb.Append("Connect Timeout=").Append(builder.ConnectTimeout > 0 ? builder.ConnectTimeout : 30).Append(';');
        return sb.ToString();
    }
}

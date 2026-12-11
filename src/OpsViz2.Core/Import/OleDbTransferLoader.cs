using System.Data.OleDb;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Import;

/// <summary>
/// Второй путь к базе — OLE DB c провайдером SQLOLEDB (он есть на рабочих
/// машинах вместе с Excel/ADODB). Нужен, когда SqlClient не может подключиться:
/// старый сертификат, старый TLS, политика безопасности, отсутствие SNI.
/// </summary>
public static class OleDbTransferLoader
{
    public const int CommandTimeoutSec = 200;

    public static void TestConnection(string connectionString)
    {
        using var connection = new OleDbConnection(SqlTransferLoader.BuildOleDbConnectionString(connectionString));
        connection.Open();
    }

    /// <summary>Версия сервера через SQLOLEDB (для диагностики).</summary>
    public static string QueryServerVersion(string connectionString)
    {
        using var connection = new OleDbConnection(SqlTransferLoader.BuildOleDbConnectionString(connectionString));
        connection.Open();
        using var command = new OleDbCommand("SELECT @@VERSION", connection) { CommandTimeout = 30 };
        return Convert.ToString(command.ExecuteScalar()) ?? "";
    }

    public static List<Operation> Load(DateRange range, string connectionString, CancellationToken cancellationToken = default)
    {
        var list = new List<Operation>();
        using var connection = new OleDbConnection(SqlTransferLoader.BuildOleDbConnectionString(connectionString));
        connection.Open();

        var sql = TransferQuery.Sql.Replace("@startTime", "?").Replace("@endTime", "?");
        using var command = new OleDbCommand(sql, connection) { CommandTimeout = CommandTimeoutSec };
        command.Parameters.Add(new OleDbParameter("startTime", OleDbType.DBTimeStamp) { Value = range.From });
        command.Parameters.Add(new OleDbParameter("endTime", OleDbType.DBTimeStamp) { Value = range.To });

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operation = TransferQuery.Map(reader);
            if (operation is not null) list.Add(operation);
        }
        return list;
    }
}

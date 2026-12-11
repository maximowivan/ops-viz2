using System.Data;
using System.Data.OleDb;
using Microsoft.Data.SqlClient;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Import;

public sealed record AuditEntry(
    string TransferId,
    DateTime? ActionTime,
    string ActionType,
    string UserName,
    string ObjectId,
    string Changeset);

/// <summary>
/// История изменений операций: oms.Audit в iomsdb — как кнопка «Аудит» в Excel.
/// SqlClient, при неудаче — OLE DB (SQLOLEDB), как и выгрузка операций.
/// </summary>
public static class AuditLoader
{
    private const int ChunkSize = 300;

    private const string AuditSql = """
        SELECT [TransferId], [ActionTime], [ActionType], [UserName], [ObjectId],
               CAST([Changeset] AS varchar(max)) AS [Changeset]
        FROM [iomsdb].[oms].[Audit]
        WHERE [TransferId] IN ({0})
        ORDER BY [ActionTime]
        """;

    public static List<AuditEntry> Load(IReadOnlyCollection<string> uids, string connectionString,
        CancellationToken cancellationToken = default)
    {
        var clean = uids
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var result = new List<AuditEntry>();
        if (clean.Count == 0) return result;

        var normalized = SqlTransferLoader.NormalizeConnectionString(connectionString);
        var attempts = new List<string>();
        try
        {
            return LoadViaSqlClient(clean, normalized, cancellationToken);
        }
        catch (Exception ex)
        {
            attempts.Add("1) SqlClient: " + ex.GetBaseException().Message.Replace(Environment.NewLine, " ").Trim());
        }

        try
        {
            return LoadViaOleDb(clean, normalized, cancellationToken);
        }
        catch (Exception ex)
        {
            attempts.Add("2) OLE DB (SQLOLEDB): " + ex.GetBaseException().Message.Replace(Environment.NewLine, " ").Trim());
        }

        throw new DatabaseLoadException(attempts);
    }

    private static List<AuditEntry> LoadViaSqlClient(List<string> uids, string connectionString, CancellationToken ct)
    {
        var result = new List<AuditEntry>();
        using var connection = new SqlConnection(connectionString);
        connection.Open();

        foreach (var chunk in uids.Chunk(ChunkSize))
        {
            ct.ThrowIfCancellationRequested();
            var parameters = chunk.Select((uid, i) => new SqlParameter("@id" + i, SqlDbType.NVarChar, 100) { Value = uid }).ToList();
            var converted = string.Join(", ", parameters.Select(p => $"TRY_CONVERT(uniqueidentifier, {p.ParameterName})"));
            var sql = string.Format(AuditSql, converted);

            using var command = new SqlCommand(sql, connection) { CommandTimeout = SqlTransferLoader.CommandTimeoutSec };
            command.Parameters.AddRange(parameters.ToArray());
            ReadEntries(command, result);
        }
        return result;
    }

    private static List<AuditEntry> LoadViaOleDb(List<string> uids, string connectionString, CancellationToken ct)
    {
        var result = new List<AuditEntry>();
        using var connection = new OleDbConnection(SqlTransferLoader.BuildOleDbConnectionString(connectionString));
        connection.Open();

        foreach (var chunk in uids.Chunk(ChunkSize))
        {
            ct.ThrowIfCancellationRequested();
            var parameters = chunk.Select((uid, i) => new OleDbParameter("id" + i, OleDbType.VarWChar) { Value = uid }).ToList();
            var converted = string.Join(", ", parameters.Select(p => $"TRY_CONVERT(uniqueidentifier, ?)"));
            var sql = string.Format(AuditSql, converted);

            using var command = new OleDbCommand(sql, connection) { CommandTimeout = SqlTransferLoader.CommandTimeoutSec };
            foreach (var parameter in parameters) command.Parameters.Add(parameter);
            ReadEntries(command, result);
        }
        return result;
    }

    private static void ReadEntries(IDbCommand command, List<AuditEntry> target)
    {
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            target.Add(new AuditEntry(
                Text(reader["TransferId"]),
                Date(reader["ActionTime"]),
                Text(reader["ActionType"]),
                Text(reader["UserName"]),
                Text(reader["ObjectId"]),
                Text(reader["Changeset"])));
        }
    }

    private static string Text(object value) => value is null or DBNull ? "" : Convert.ToString(value) ?? "";

    private static DateTime? Date(object value)
    {
        if (value is null or DBNull) return null;
        try
        {
            return Convert.ToDateTime(value);
        }
        catch
        {
            return null;
        }
    }
}

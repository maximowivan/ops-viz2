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
/// История изменений операций: таблица oms.Audit в iomsdb (кто и когда менял
/// операцию, ввод масс вручную, закрытие и т. п.) — как кнопка «Аудит» в Excel.
/// </summary>
public static class AuditLoader
{
    private const int ChunkSize = 300;

    private const string AuditSqlTemplate = """
        SELECT [TransferId], [ActionTime], [ActionType], [UserName], [ObjectId],
               CAST([Changeset] AS varchar(max)) AS [Changeset]
        FROM [iomsdb].[oms].[Audit]
        WHERE [TransferId] IN ({0})
        ORDER BY [ActionTime]
        """;

    /// <summary>UID операций из Excel/базы (могут быть в фигурных скобках) → записи аудита.</summary>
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

        using var connection = new SqlConnection(connectionString);
        connection.Open();

        foreach (var chunk in clean.Chunk(ChunkSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parameters = new List<SqlParameter>();
            var placeholders = new List<string>();
            for (var i = 0; i < chunk.Length; i++)
            {
                var name = "@id" + i;
                placeholders.Add(name);
                parameters.Add(new SqlParameter(name, System.Data.SqlDbType.NVarChar, 100) { Value = chunk[i] });
            }

            var converted = string.Join(", ", placeholders.Select(p => $"TRY_CONVERT(uniqueidentifier, {p})"));
            var sql = string.Format(AuditSqlTemplate, converted);

            using var command = new SqlCommand(sql, connection) { CommandTimeout = SqlTransferLoader.CommandTimeoutSec };
            command.Parameters.AddRange(parameters.ToArray());
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(new AuditEntry(
                    Text(reader["TransferId"]),
                    Date(reader["ActionTime"]),
                    Text(reader["ActionType"]),
                    Text(reader["UserName"]),
                    Text(reader["ObjectId"]),
                    Text(reader["Changeset"])));
            }
        }

        return result;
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

using System.Data;
using Microsoft.Data.SqlClient;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Import;

/// <summary>
/// Прямая выгрузка операций из I-OMS (iomsdb, таблица oms.Transfer) — тот же
/// запрос, что кнопка «Операции» в Excel, но параметризованный и без Excel.
/// Только SELECT: приложение физически не может изменить базу.
/// </summary>
public static class SqlTransferLoader
{
    public const int CommandTimeoutSec = 200;

    /// <summary>Проверенная на предприятии строка (Windows-авторизация, без пароля).</summary>
    public const string DefaultConnectionString =
        "Data Source=PISQL3;Initial Catalog=iomsdb;Integrated Security=SSPI";

    private const string TransferSql = """
        SELECT oms.Transfer.TransferUID, oms.Transfer.StartTime, oms.Transfer.EndTime,
               ObjectSource.ObjectName AS SourceName, ObjectDestination.ObjectName AS DestinationName,
               ProductSource.ProductName AS SourceProduct, ProductDestination.ProductName AS DestProduct,
               oms.Transfer.SourceFlow, oms.Transfer.DestFlow,
               oms.Transfer.SourceMass, oms.Transfer.DestinationMass, oms.Transfer.ShiftMasses,
               oms.Transfer.SourceTagMass, oms.Transfer.DestTagMass,
               oms.Transfer.SourceMassManualInput, oms.Transfer.DestinationMassManualInput
        FROM oms.Transfer
        INNER JOIN oms.Object AS ObjectSource ON oms.Transfer.SourceUID = ObjectSource.ObjectUID
        INNER JOIN oms.Object AS ObjectDestination ON oms.Transfer.DestinationUID = ObjectDestination.ObjectUID
        LEFT OUTER JOIN oms.Product AS ProductDestination ON oms.Transfer.DestProductUID = ProductDestination.ProductUID
        LEFT OUTER JOIN oms.Product AS ProductSource ON oms.Transfer.SourceProductUID = ProductSource.ProductUID
        WHERE (ObjectSource.ObjectName <> ObjectDestination.ObjectName)
          AND oms.Transfer.StartTime >= @startTime AND oms.Transfer.StartTime <= @endTime
          AND (oms.Transfer.EndTime <= @endTime OR oms.Transfer.EndTime IS NULL)
        ORDER BY oms.Transfer.StartTime, oms.Transfer.EndTime
        """;

    public static void TestConnection(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
    }

    /// <summary>
    /// Excel хранит OLEDB-строку «Provider=SQLOLEDB;...»; SqlClient такой префикс
    /// не понимает — вырезаем, остальное (Data Source, Initial Catalog, Integrated Security).
    /// </summary>
    public static string NormalizeConnectionString(string? raw)
    {
        var text = (raw ?? "").Trim();
        var provider = text.IndexOf("Provider=", StringComparison.OrdinalIgnoreCase);
        if (provider >= 0)
        {
            var end = text.IndexOf(';', provider);
            if (end >= 0) text = (text[..provider] + text[(end + 1)..]).TrimStart(' ', ';');
        }
        return text.Trim();
    }

    public static List<Operation> Load(DateRange range, string connectionString, CancellationToken cancellationToken = default)
    {
        var list = new List<Operation>();
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(TransferSql, connection) { CommandTimeout = CommandTimeoutSec };
        command.Parameters.Add("@startTime", SqlDbType.DateTime).Value = range.From;
        command.Parameters.Add("@endTime", SqlDbType.DateTime).Value = range.To;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operation = Map(reader);
            if (operation is not null) list.Add(operation);
        }
        return list;
    }

    private static string Text(object value) => value is null or DBNull ? "" : Convert.ToString(value) ?? "";

    private static Operation? Map(IDataRecord row)
    {
        var sourceName = Text(row["SourceName"]);
        var destinationName = Text(row["DestinationName"]);
        if (string.IsNullOrWhiteSpace(sourceName) || string.IsNullOrWhiteSpace(destinationName)) return null;

        var sourceProduct = Text(row["SourceProduct"]);
        var sourceFlow = Text(row["SourceFlow"]);
        var destProduct = Text(row["DestProduct"]);
        var destFlow = Text(row["DestFlow"]);

        var sourceMass = NullableDouble(row["SourceMass"]) ?? 0;
        var destMass = NullableDouble(row["DestinationMass"]) ?? 0;
        var sourceManual = NullableDouble(row["SourceMassManualInput"]) ?? -1;
        var destManual = NullableDouble(row["DestinationMassManualInput"]) ?? -1;

        // Отрицательная приборная масса = «нет данных»; ручной ввод действует только > 0.
        double? autoSource = sourceMass < 0 ? null : sourceMass;
        double? autoDest = destMass < 0 ? null : destMass;
        double? manualSource = sourceManual > 0 ? sourceManual : null;
        double? manualDest = destManual > 0 ? destManual : null;

        var start = NullableDate(row["StartTime"]);
        var end = NullableDate(row["EndTime"]);

        return new Operation
        {
            SourceName = sourceName.Trim(),
            ReceiverName = destinationName.Trim(),
            Start = start ?? DateTime.MinValue,
            End = end,
            SourceProduct = CleanProduct(sourceProduct, sourceFlow),
            ReceiverProduct = CleanProduct(destProduct, destFlow),
            SourceMass = manualSource ?? autoSource,
            ReceiverMass = manualDest ?? autoDest,
            ManualSourceMass = manualSource,
            ManualReceiverMass = manualDest,
            Uid = CleanText(row["TransferUID"]),
            SourceTag = CleanText(row["SourceTagMass"]),
            ReceiverTag = CleanText(row["DestTagMass"]),
            ShiftMasses = CleanText(row["ShiftMasses"])
        };
    }

    private static string? CleanProduct(string product, string flow)
    {
        var text = flow.Length > 0
            ? (product.Length > 0 ? product + ". " + flow : flow)
            : product;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? CleanText(object value)
    {
        var text = Text(value);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static double? NullableDouble(object value)
    {
        if (value is null or DBNull) return null;
        try
        {
            return Convert.ToDouble(value);
        }
        catch
        {
            return null;
        }
    }

    private static DateTime? NullableDate(object value)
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

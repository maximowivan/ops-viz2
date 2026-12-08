using System.Globalization;
using System.Text;
using ExcelDataReader;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Import;

/// <summary>
/// Чтение операций из Excel-выгрузки I-OMS (лист «Операции»).
/// Заголовки ищутся в первых 60 строках, сравнение — по нормализованному
/// тексту (регистр, ё/е, пробелы и пунктуация не важны).
/// </summary>
public static class ExcelOperationsReader
{
    static ExcelOperationsReader()
    {
        // ExcelDataReader на .NET Core требует провайдер кодировок для старых .xls.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static readonly string[] Required =
    {
        "названиеисточника", "названиеприемника", "времяначала", "времяконца",
        "продуктпоисточнику", "продуктпоприемнику", "источник", "приемник"
    };

    private static readonly string[] Optional =
    {
        "uidоперации", "тегисточника", "тегприемника",
        "ручнойвводмассыист", "ручнойвводмассыпр",
        "ручнойвводмассыисточника", "ручнойвводмассыприемника",
        "массыпосменам"
    };

    public static List<Operation> Read(string path, string sheetName = "Операции")
    {
        var list = new List<Operation>();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = ExcelReaderFactory.CreateReader(stream);

        var sheetFound = false;
        do
        {
            if (Normalize(reader.Name) == Normalize(sheetName))
            {
                sheetFound = true;
                break;
            }
        } while (reader.NextResult());

        if (!sheetFound)
            throw new InvalidDataException($"Не найден лист '{sheetName}' в файле {Path.GetFileName(path)}");

        Dictionary<string, int>? columns = null;
        var guard = 0;
        while (reader.Read())
        {
            if (columns is null)
            {
                columns = TryMapHeader(reader);
                if (columns is null && ++guard > 60)
                    throw new InvalidDataException($"Не найдена строка заголовков на листе '{sheetName}'");
                continue;
            }

            var operation = ReadRow(reader, columns);
            if (operation is not null) list.Add(operation);
        }

        return list;
    }

    private static string Normalize(string? value)
    {
        if (value is null) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            var c = ch is 'ё' or 'Ё' ? 'е' : ch;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static Dictionary<string, int>? TryMapHeader(IExcelDataReader reader)
    {
        var map = new Dictionary<string, int>();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var key = Normalize(AsString(reader.GetValue(i)));
            if (key.Length > 0) map.TryAdd(key, i);
        }

        foreach (var name in Required)
            if (!map.ContainsKey(name)) return null;

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Required) result[name] = map[name];
        foreach (var name in Optional)
            if (map.TryGetValue(name, out var index) && !result.ContainsKey(name)) result[name] = index;
        return result;
    }

    private static string? AsString(object? value)
    {
        return value switch
        {
            null => null,
            string s => s,
            DateTime dt => dt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };
    }

    private static Operation? ReadRow(IExcelDataReader reader, Dictionary<string, int> columns)
    {
        var source = AsString(reader.GetValue(columns["названиеисточника"]));
        var receiver = AsString(reader.GetValue(columns["названиеприемника"]));
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(receiver)) return null;

        var autoSource = SanitizeMass(ToDouble(reader.GetValue(columns["источник"])));
        var autoReceiver = SanitizeMass(ToDouble(reader.GetValue(columns["приемник"])));
        var manualSource = PositiveMass(GetOptionalDouble(reader, columns, "ручнойвводмассыист", "ручнойвводмассыисточника"));
        var manualReceiver = PositiveMass(GetOptionalDouble(reader, columns, "ручнойвводмассыпр", "ручнойвводмассыприемника"));

        var operation = new Operation
        {
            SourceName = source.Trim(),
            ReceiverName = receiver.Trim(),
            Start = ToDate(reader.GetValue(columns["времяначала"])) ?? DateTime.MinValue,
            End = ToDate(reader.GetValue(columns["времяконца"])),
            SourceProduct = Clean(AsString(reader.GetValue(columns["продуктпоисточнику"]))),
            ReceiverProduct = Clean(AsString(reader.GetValue(columns["продуктпоприемнику"]))),
            SourceMass = manualSource ?? autoSource,
            ReceiverMass = manualReceiver ?? autoReceiver,
            ManualSourceMass = manualSource,
            ManualReceiverMass = manualReceiver,
            Uid = Clean(GetOptionalString(reader, columns, "uidоперации")),
            SourceTag = Clean(GetOptionalString(reader, columns, "тегисточника")),
            ReceiverTag = Clean(GetOptionalString(reader, columns, "тегприемника")),
            ShiftMasses = Clean(GetOptionalString(reader, columns, "массыпосменам"))
        };
        return operation;
    }

    private static string? GetOptionalString(IExcelDataReader reader, Dictionary<string, int> columns, string name) =>
        columns.TryGetValue(name, out var index) ? AsString(reader.GetValue(index)) : null;

    private static double? GetOptionalDouble(IExcelDataReader reader, Dictionary<string, int> columns, params string[] names)
    {
        foreach (var name in names)
            if (columns.TryGetValue(name, out var index))
            {
                var value = ToDouble(reader.GetValue(index));
                if (value.HasValue) return value;
            }
        return null;
    }

    private static double? SanitizeMass(double? value) => value is null or < 0 ? null : value;

    private static double? PositiveMass(double? value) => value is > 0 ? value : null;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static readonly CultureInfo[] DateCultures =
    {
        new("ru-RU"),
        CultureInfo.InvariantCulture,
        CultureInfo.CurrentCulture
    };

    public static DateTime? ToDate(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case DateTime dt:
                return dt;
            case double d:
                return TryOADate(d);
            case float f:
                return TryOADate(f);
            case decimal m:
                return TryOADate((double)m);
        }

        var text = (value as string ?? value.ToString() ?? "").Trim();
        if (text.Length == 0) return null;

        foreach (var culture in DateCultures)
            if (DateTime.TryParse(text, culture, DateTimeStyles.None, out var parsed))
                return parsed;

        return double.TryParse(text.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var oa)
            ? TryOADate(oa)
            : null;
    }

    private static DateTime? TryOADate(double value)
    {
        try
        {
            return DateTime.FromOADate(value);
        }
        catch
        {
            return null;
        }
    }

    public static double? ToDouble(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case double d:
                return d;
            case float f:
                return f;
            case decimal m:
                return (double)m;
            case int i:
                return i;
            case long l:
                return l;
            case short s:
                return s;
        }

        var text = (value as string ?? value.ToString() ?? "").Trim()
            .Replace('\u00A0', ' ').Replace(" ", "");
        if (text.EndsWith('т') || text.EndsWith('Т')) text = text[..^1].Trim();
        if (text.Length == 0 || text == "-") return null;

        if (double.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out var parsed)) return parsed;
        if (double.TryParse(text, NumberStyles.Any, new CultureInfo("ru-RU"), out parsed)) return parsed;
        if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed)) return parsed;

        var swapped = text.Contains(',') && !text.Contains('.')
            ? text.Replace(',', '.')
            : text.Replace('.', ',');
        if (double.TryParse(swapped, NumberStyles.Any, new CultureInfo("ru-RU"), out parsed)) return parsed;
        return double.TryParse(swapped, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ? parsed : null;
    }
}

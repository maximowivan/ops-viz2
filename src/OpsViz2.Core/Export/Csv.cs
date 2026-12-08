using System.Globalization;
using System.Text;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Import;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Export;

/// <summary>Выгрузка в CSV для Excel (разделитель «;», UTF-8 с BOM, дробь через запятую).</summary>
public static class Csv
{
    private static readonly CultureInfo Ru = new("ru-RU");

    public static void Write(string path, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static string Escape(string? value)
    {
        value ??= "";
        return value.Contains(';') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    public static string Number(double? value) =>
        value?.ToString("0.###", Ru) ?? "";

    public static string Date(DateTime? value) =>
        value?.ToString("dd.MM.yyyy HH:mm:ss", Ru) ?? "";

    public static string Time(DateTime? value) =>
        value?.ToString("HH:mm:ss", Ru) ?? "";
}

/// <summary>Операции: выгрузка и чтение CSV с теми же колонками, что лист «Операции» Excel.</summary>
public static class OperationsCsv
{
    public static readonly string[] Headers =
    {
        "Название источника", "Название приемника", "Время начала", "Время конца",
        "Продукт по источнику", "Продукт по приёмнику", "Источник", "Приемник",
        "UID операции", "Тег источника", "Тег приемника",
        "Ручной ввод массы (ист.)", "Ручной ввод массы (пр.)", "Массы по сменам"
    };

    public static void Write(string path, IEnumerable<Operation> operations)
    {
        var rows = operations.Select(o => (IReadOnlyList<string?>)new string?[]
        {
            o.SourceName, o.ReceiverName,
            Csv.Date(o.Start == DateTime.MinValue ? null : o.Start),
            Csv.Date(o.End),
            o.SourceProduct, o.ReceiverProduct,
            Csv.Number(o.SourceMass), Csv.Number(o.ReceiverMass),
            o.Uid, o.SourceTag, o.ReceiverTag,
            Csv.Number(o.ManualSourceMass), Csv.Number(o.ManualReceiverMass),
            o.ShiftMasses
        });
        Csv.Write(path, Headers, rows);
    }

    /// <summary>Читает CSV, выгруженный этим приложением (или лист «Операции», сохраненный в CSV).</summary>
    public static List<Operation> Read(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8);
        if (lines.Length < 2) return new List<Operation>();

        var headers = Split(lines[0]).Select(Normalize).ToList();
        int Index(params string[] names)
        {
            foreach (var name in names)
            {
                var i = headers.IndexOf(Normalize(name));
                if (i >= 0) return i;
            }
            return -1;
        }

        var idx = new
        {
            Source = Index("Название источника"),
            Receiver = Index("Название приемника"),
            Start = Index("Время начала"),
            End = Index("Время конца"),
            SourceProduct = Index("Продукт по источнику"),
            ReceiverProduct = Index("Продукт по приёмнику", "Продукт по приемнику"),
            SourceMass = Index("Источник"),
            ReceiverMass = Index("Приемник"),
            Uid = Index("UID операции"),
            SourceTag = Index("Тег источника"),
            ReceiverTag = Index("Тег приемника"),
            ManualSource = Index("Ручной ввод массы (ист.)"),
            ManualReceiver = Index("Ручной ввод массы (пр.)"),
            ShiftMasses = Index("Массы по сменам")
        };

        var result = new List<Operation>();
        foreach (var line in lines.Skip(1))
        {
            var cells = Split(line);
            if (cells.Count == 0) continue;
            var source = Cell(cells, idx.Source);
            var receiver = Cell(cells, idx.Receiver);
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(receiver)) continue;

            var manualSource = ExcelOperationsReader.ToDouble(ParseNumber(Cell(cells, idx.ManualSource)));
            var manualReceiver = ExcelOperationsReader.ToDouble(ParseNumber(Cell(cells, idx.ManualReceiver)));

            result.Add(new Operation
            {
                SourceName = source.Trim(),
                ReceiverName = receiver.Trim(),
                Start = ExcelOperationsReader.ToDate(Cell(cells, idx.Start)) ?? DateTime.MinValue,
                End = ExcelOperationsReader.ToDate(Cell(cells, idx.End)),
                SourceProduct = Clean(Cell(cells, idx.SourceProduct)),
                ReceiverProduct = Clean(Cell(cells, idx.ReceiverProduct)),
                SourceMass = manualSource is > 0 ? manualSource : ExcelOperationsReader.ToDouble(Cell(cells, idx.SourceMass)),
                ReceiverMass = manualReceiver is > 0 ? manualReceiver : ExcelOperationsReader.ToDouble(Cell(cells, idx.ReceiverMass)),
                ManualSourceMass = manualSource is > 0 ? manualSource : null,
                ManualReceiverMass = manualReceiver is > 0 ? manualReceiver : null,
                Uid = Clean(Cell(cells, idx.Uid)),
                SourceTag = Clean(Cell(cells, idx.SourceTag)),
                ReceiverTag = Clean(Cell(cells, idx.ReceiverTag)),
                ShiftMasses = Clean(Cell(cells, idx.ShiftMasses))
            });
        }
        return result;
    }

    /// <summary>Выгрузка собранных тегов для DataLink/PI: тег, момент времени, цепочка.</summary>
    public static void WriteTags(string path, IEnumerable<TagSample> samples)
    {
        var headers = new[] { "Тег", "Момент времени", "Цепочка" };
        var rows = new List<IReadOnlyList<string?>>();
        foreach (var sample in samples)
        {
            var chain = string.Join(" → ", sample.Chain);
            if (sample.Times.Count == 0)
                rows.Add(new string?[] { sample.Tag, "", chain });
            foreach (var time in sample.Times)
                rows.Add(new string?[] { sample.Tag, Csv.Date(time), chain });
        }
        Csv.Write(path, headers, rows);
    }

    public static void WriteAudit(string path, IEnumerable<AuditEntry> entries)
    {
        var headers = new[] { "TransferId", "ActionTime", "ActionType", "UserName", "ObjectId", "Changeset" };
        var rows = entries.Select(e => (IReadOnlyList<string?>)new string?[]
        {
            e.TransferId, Csv.Date(e.ActionTime), e.ActionType, e.UserName, e.ObjectId, e.Changeset
        });
        Csv.Write(path, headers, rows);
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

    private static string? Cell(List<string> cells, int index) =>
        index >= 0 && index < cells.Count ? cells[index] : null;

    private static string ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        // В CSV числа пишутся с запятой; ExcelOperationsReader.ToDouble понимает строки.
        return text;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> Split(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ';')
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        result.Add(sb.ToString());
        return result;
    }
}

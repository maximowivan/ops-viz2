using OpsViz2.Core.Import;

namespace OpsViz2.Core.Tests;

public class ExcelReaderTests
{
    private static string FixturePath =>
        Path.Combine(AppContext.BaseDirectory, "data", "operations-sample.xlsx");

    [Fact]
    public void Reads_operations_from_operations_sheet()
    {
        var operations = ExcelOperationsReader.Read(FixturePath);

        Assert.Equal(3, operations.Count);

        var first = operations[0];
        Assert.Equal("Цех 1.Резервуар 1", first.SourceName);
        Assert.Equal("Цех 2.Установка", first.ReceiverName);
        Assert.Equal(new DateTime(2026, 9, 30, 12, 1, 0), first.Start);
        Assert.Equal(new DateTime(2026, 9, 30, 16, 0, 0), first.End);
        Assert.Equal(100.5, first.SourceMass);
        Assert.Equal(101.25, first.ReceiverMass);
        Assert.Equal("Бензин", first.SourceProduct);
        Assert.Equal("TAG:SRC:1", first.SourceTag);
        Assert.Equal("{11111111-1111-1111-1111-111111111111}", first.Uid);
    }

    [Fact]
    public void Open_operation_has_no_end_and_manual_mass_wins()
    {
        var operations = ExcelOperationsReader.Read(FixturePath);
        var open = operations[1];

        Assert.Null(open.End);
        Assert.Equal(52.5, open.ManualReceiverMass); // ручной ввод подставлен вместо пустой приборной массы
        Assert.Equal(52.5, open.ReceiverMass);
        Assert.Equal(50, open.SourceMass);
        Assert.False(open.NoData);
    }

    [Fact]
    public void Missing_sheet_throws_clear_error()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            ExcelOperationsReader.Read(FixturePath, sheetName: "НетТакого"));
        Assert.Contains("НетТакого", exception.Message);
    }
}

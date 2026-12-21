using OpsViz2.Core.Analytics;
using OpsViz2.Core.Models;

namespace OpsViz2.Core.Tests;

public class OpTagReportTests
{
    private static Operation MakeOp(string? sourceTag, string? receiverTag, double? srcMass, double? dstMass) => new()
    {
        SourceName = "A", ReceiverName = "B",
        Start = new DateTime(2026, 12, 1, 12, 0, 0),
        End = new DateTime(2026, 12, 1, 13, 0, 0),
        SourceTag = sourceTag, ReceiverTag = receiverTag,
        SourceMass = srcMass, ReceiverMass = dstMass
    };

    [Theory]
    [InlineData(null, 10.0, "нет массы")]
    [InlineData(10.0, null, "нет массы")]
    [InlineData(0.0, 10.0, "нулевая масса")]
    [InlineData(10.0, 0.0, "нулевая масса")]
    [InlineData(100.0, 120.0, "расхождение 16.7%")]
    [InlineData(100.0, 101.0, "")]
    public void IssueFor_detects_missing_zero_and_diverged(double? src, double? dst, string expected)
    {
        Assert.Equal(expected, OpTagReport.IssueFor(MakeOp("S", "D", src, dst)));
    }

    [Fact]
    public void Build_returns_two_rows_per_operation_and_keeps_missing_tag()
    {
        var op = MakeOp("SRC_TAG", null, 10.0, 10.0);
        var rows = OpTagReport.Build(new[] { op }, new DateTime(2026, 12, 1, 14, 0, 0));

        Assert.Equal(2, rows.Count);
        Assert.Equal("источник", rows[0].Side);
        Assert.Equal("SRC_TAG", rows[0].Tag);
        Assert.Equal("приёмник", rows[1].Side);
        Assert.False(rows[1].HasTag);
        Assert.Equal(new DateTime(2026, 12, 1, 13, 0, 0), rows[0].End);
    }

    [Fact]
    public void Open_operation_uses_processed_time_as_end()
    {
        var op = new Operation
        {
            SourceName = "A", ReceiverName = "B",
            Start = new DateTime(2026, 12, 1, 12, 0, 0), End = null,
            SourceTag = "T", SourceMass = 1, ReceiverMass = 1
        };
        var processed = new DateTime(2026, 12, 1, 15, 30, 0);
        var rows = OpTagReport.Build(new[] { op }, processed);
        Assert.Equal(processed, rows[0].End);
        Assert.Equal(processed, rows[1].End);
    }

    [Fact]
    public void RequiredReads_are_unique_tag_moment_pairs()
    {
        var ops = new[]
        {
            MakeOp("T1", "T2", 1, 1),
            MakeOp("T1", "T2", 2, 2)
        };
        var rows = OpTagReport.Build(ops, DateTime.Now);
        var reads = OpTagReport.RequiredReads(rows);
        // T1@12:00, T1@13:00, T2@12:00, T2@13:00 — пары повторяются у двух операций
        Assert.Equal(4, reads.Count);
    }
}

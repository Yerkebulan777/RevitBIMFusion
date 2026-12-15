using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

/// <summary>Итоговый отчёт: блок на уровень, уникальные причины с числом, ошибки первыми, затем частые.</summary>
public class DimensionCopyReportTests
{
    [Fact]
    public void ReasonsAreGroupedPerLevelErrorsFirstThenByCount()
    {
        var created = new Dictionary<string, int> { ["03 Этаж"] = 28, ["04 Этаж"] = 5 };
        ReportReason[] reasons =
        [
            new("03 Этаж", false, "a"),
            new("03 Этаж", false, "b"),
            new("03 Этаж", false, "b"),
            new("03 Этаж", true, "boom"),
            new("04 Этаж", false, "a"),
        ];

        string[] lines = [.. DimensionCopyReport.ByLevel(created, reasons)];

        Assert.Equal(
            [
                "Уровень: 03 Этаж  28 (создано)",
                "      1 (ошибка) - boom",
                "      2 (пропуск) - b",
                "      1 (пропуск) - a",
                string.Empty,
                "Уровень: 04 Этаж  5 (создано)",
                "      1 (пропуск) - a",
                string.Empty,
            ],
            lines);
    }

    [Fact]
    public void ViewsOnTheSameLevelShareOneBlock()
    {
        var created = new Dictionary<string, int>();
        DimensionCopyReport.AddCreated(created, "03 Этаж", 2);
        DimensionCopyReport.AddCreated(created, "03 Этаж", 3);

        string[] lines = [.. DimensionCopyReport.ByLevel(created, [new("03 Этаж", false, "a"), new("03 Этаж", false, "a")])];

        Assert.Equal(["Уровень: 03 Этаж  5 (создано)", "      2 (пропуск) - a", string.Empty], lines);
    }

    [Fact]
    public void EveryStatusHasReportText() =>
        Assert.All(Enum.GetValues<DimensionCopyStatus>(), status => Assert.False(string.IsNullOrWhiteSpace(status.ToText())));

    [Fact]
    public void LevelWithoutProblemsIsOnlyAHeader()
    {
        string[] lines = [.. DimensionCopyReport.ByLevel(new Dictionary<string, int> { ["05 Этаж"] = 3 }, [])];

        Assert.Equal(["Уровень: 05 Этаж  3 (создано)", string.Empty], lines);
    }
}

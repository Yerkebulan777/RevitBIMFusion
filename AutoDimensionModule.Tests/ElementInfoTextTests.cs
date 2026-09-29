using ElementInfoModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ElementInfoTextTests
{
    [Fact]
    public void FormatSortsByCategoryTypeParametersThenId()
    {
        ElementInfoRecord[] records =
        [
            Row("Walls", "Basic Wall: B", 2, "L2", "M2"),
            Row("Doors", "Single: 800", 9, "L1", "D"),
            Row("Walls", "Basic Wall: A", 8, "L1", "M2"),
            Row("Walls", "Basic Wall: A", 3, "L1", "M1"),
            Row("Walls", "Basic Wall: A", 4, "", "M1"),
        ];

        string text = ElementInfoText.Format(records);
        string nl = Environment.NewLine;

        Assert.Equal(
            $"Doors Single: 800 ElementId: 9; Level: L1; Mark: D{nl}"
            + $"Walls Basic Wall: A ElementId: 4; Mark: M1{nl}"
            + $"Walls Basic Wall: A ElementId: 3; Level: L1; Mark: M1{nl}"
            + $"Walls Basic Wall: A ElementId: 8; Level: L1; Mark: M2{nl}"
            + $"Walls Basic Wall: B ElementId: 2; Level: L2; Mark: M2{nl}",
            text);
    }

    [Fact]
    public void FormatOmitsEmptyType()
    {
        string text = ElementInfoText.Format([Row("Rooms", "", 15, "", "")]);
        string nl = Environment.NewLine;

        Assert.Equal($"Rooms ElementId: 15{nl}", text);
    }

    [Fact]
    public void FormatEmptySelectionIsEmpty()
    {
        Assert.Equal("", ElementInfoText.Format([]));
    }

    [Fact]
    public void SummaryCountsElementsByCategory()
    {
        ElementInfoRecord[] records =
        [
            Row("Walls", "Basic Wall: A", 2, "L1", "M"),
            Row("Lines", "<Thin Lines>", 9, "", ""),
            Row("Walls", "Basic Wall: B", 3, "L2", "M"),
            Row("Lines", "<Thin Lines>", 4, "", ""),
        ];

        string text = ElementInfoText.Summary(records);
        string nl = Environment.NewLine;

        Assert.Equal($"Выбрано: 4{nl}Lines: 2{nl}Walls: 2", text);
    }

    private static ElementInfoRecord Row(string category, string type, long id, string level, string mark) =>
        new(
            category,
            type,
            id,
            [
                new ElementInfoParameter(level.Length == 0 ? "" : "Level", level),
                new ElementInfoParameter(mark.Length == 0 ? "" : "Mark", mark),
            ]);
}

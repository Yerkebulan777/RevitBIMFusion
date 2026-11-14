using ElementInfoModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ElementInfoTextTests
{
    [Fact]
    public void FormatSortsByClassNameThenId()
    {
        ElementInfoRecord[] records =
        [
            new("Wall", 8),
            new("FamilyInstance", 9),
            new("Wall", 3),
            new("Wall", 4),
            new("Dimension", 2),
        ];

        string text = ElementInfoText.Format(records);
        string nl = Environment.NewLine;

        Assert.Equal(
            $"Dimension ElementId: 2{nl}"
            + $"FamilyInstance ElementId: 9{nl}"
            + $"Wall ElementId: 3{nl}"
            + $"Wall ElementId: 4{nl}"
            + $"Wall ElementId: 8{nl}",
            text);
    }

    [Fact]
    public void FormatEmptySelectionIsEmpty()
    {
        Assert.Equal("", ElementInfoText.Format([]));
    }

    [Fact]
    public void SummaryCountsElementsByClassName()
    {
        ElementInfoRecord[] records =
        [
            new("Wall", 2),
            new("DetailLine", 9),
            new("Wall", 3),
            new("DetailLine", 4),
        ];

        string text = ElementInfoText.Summary(records);
        string nl = Environment.NewLine;

        Assert.Equal($"Выбрано: 4{nl}DetailLine: 2{nl}Wall: 2", text);
    }
}

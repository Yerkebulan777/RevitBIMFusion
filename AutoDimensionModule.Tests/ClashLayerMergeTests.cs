using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashLayerMergeTests
{
    private const long Wall = 10;
    private const long OtherWall = 11;
    private const long Duct = 20;
    private const long Insulation = 21;
    private const long Lining = 22;
    private const long SecondInsulation = 23;

    [Fact]
    public void InsulationRowStandsForTheDuctRowOfTheSameWall()
    {
        ClashIssue duct = Row("Конфликт91", Wall, Duct);
        ClashIssue insulation = Row("Конфликт92", Wall, Insulation);

        Merge(duct, insulation);

        Assert.False(insulation.IsInner);
        Assert.True(duct.IsInner);
        Assert.Same(duct, Assert.Single(insulation.Inner));
    }

    [Fact]
    public void DuctRowStandsForTheLiningRow()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue lining = Row("lining", Wall, Lining);

        Merge(lining, duct);

        Assert.True(lining.IsInner);
        Assert.Same(lining, Assert.Single(duct.Inner));
    }

    [Fact]
    public void RowsOfDifferentWallsStaySeparate()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue insulation = Row("insulation", OtherWall, Insulation);

        Merge(duct, insulation);

        Assert.False(duct.IsInner);
        Assert.Empty(insulation.Inner);
    }

    // No single row is the outer one, so hiding any of them could write a status the user never saw.
    [Fact]
    public void TwoEquallyLargeRowsLeaveTheWholeGroupVisible()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue first = Row("first", Wall, Insulation);
        ClashIssue second = Row("second", Wall, SecondInsulation);

        Merge(duct, first, second);

        Assert.All(new[] { duct, first, second }, row => Assert.False(row.IsInner));
        Assert.All(new[] { duct, first, second }, row => Assert.Empty(row.Inner));
    }

    [Fact]
    public void MergingAgainDoesNotDuplicateTheHiddenRows()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue insulation = Row("insulation", Wall, Insulation);

        Merge(duct, insulation);
        Merge(duct, insulation);

        Assert.Single(insulation.Inner);
    }

    [Fact]
    public void PairStaysOpenUntilBothRowsAreResolved()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue insulation = Row("insulation", Wall, Insulation, ClashStatus.Resolved);
        Merge(duct, insulation);

        Assert.Equal(ClashStatus.New, insulation.Status);

        duct.MarkedResolved = true;
        Assert.Equal(ClashStatus.Resolved, insulation.Status);
    }

    [Fact]
    public void ResolutionWritesTheHiddenRowFirstAndFinishesAfterAFailure()
    {
        ClashIssue duct = Row("duct", Wall, Duct);
        ClashIssue insulation = Row("insulation", Wall, Insulation);
        Merge(duct, insulation);
        var written = new List<string>();

        Assert.False(insulation.SaveResolution(row =>
        {
            written.Add(row.Name);
            return row == duct;
        }));
        Assert.True(insulation.SaveResolution(row =>
        {
            written.Add(row.Name);
            return true;
        }));

        Assert.Equal(["duct", "insulation", "insulation"], written);
    }

    private static ClashIssue Row(string name, long wall, long service, ClashStatus status = ClashStatus.New) =>
        new(name, "", status, "", new ClashElement(wall, "AR"), new ClashElement(service, "OV"), null, RowFingerprint: name);

    private static void Merge(params ClashIssue[] rows) => ClashIssue.MergeLayers(rows, item => item.Id switch
    {
        Insulation or SecondInsulation => (Duct, ClashLayer.Insulation),
        Lining => (Duct, ClashLayer.Lining),
        _ => null,
    });
}

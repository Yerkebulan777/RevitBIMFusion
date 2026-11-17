using AutoDimensionModule.Models;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

public sealed class RunLinesTests
{
    private static RunLines Sample() => new([Line(1, 0), Line(2, 100)], [Line(3, 0)]);

    [Fact]
    public void IsEmptyOnlyWhenBothListsAreEmpty()
    {
        Assert.True(new RunLines([], []).IsEmpty);
        Assert.False(new RunLines([Line(1, 0)], []).IsEmpty);
        Assert.False(new RunLines([], [Line(3, 0)]).IsEmpty);
    }

    [Fact]
    public void PerimeterChainsComeFirstInACopy()
    {
        RunLines lines = Sample();
        List<DimLine> ordered = lines.PerimeterFirst;
        Assert.Equal([3, 1, 2], ordered.Select(line => line.TraceId));

        ordered.Clear();
        Assert.Equal(2, lines.Rooms.Count);
        Assert.Single(lines.Perimeter);
    }

    [Fact]
    public void RemoveAllCountsBothLists()
    {
        RunLines lines = Sample();
        Assert.Equal(2, lines.RemoveAll(line => line.TraceId != 2));
        Assert.Equal([2], lines.Rooms.Select(line => line.TraceId));
        Assert.Empty(lines.Perimeter);
    }

    [Fact]
    public void DeconstructsAsRoomsThenPerimeter()
    {
        (List<DimLine> rooms, List<DimLine> perimeter) = Sample();
        Assert.Equal([1, 2], rooms.Select(line => line.TraceId));
        Assert.Equal([3], perimeter.Select(line => line.TraceId));
    }
}

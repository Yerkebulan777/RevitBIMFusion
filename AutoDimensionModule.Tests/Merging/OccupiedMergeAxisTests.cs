using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class OccupiedMergeAxisTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void OccupancyRequiresPositiveOverlapOnTheSameAxis(int sign)
    {
        var axis = Line(10, 3344, length: 29330).Span;
        DimLine other = Line(11, sign * 3344, sign) with { AlongMin = Mm(20324), AlongMax = Mm(25851) };
        Assert.True(RoomLineMerger.OverlapsAxis(axis, other));
        Assert.False(RoomLineMerger.OverlapsAxis(axis, other with { AlongMin = Mm(29330), AlongMax = Mm(30000) }));
        Assert.False(RoomLineMerger.OverlapsAxis(axis, Line(12, sign * 3345, sign)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AllOverlappingLinesCanMergeTogether(bool exhaustive)
    {
        using var thresholds = new PairMinScoreScope(-100, -100);
        DimLine[] lines = [Line(10, 0), Line(11, 0), Line(12, 0, -1), Line(13, 0)];
        var context = Context(new());
        DimLine result = Assert.Single(exhaustive ? RoomLineMerger.MergeAcrossRoomsExhaustively(lines, context)
            : RoomLineMerger.MergeAcrossRooms(lines, context));
        Assert.Equal([10L, 11L, 12L, 13L], result.OwnBoundaryElementIds.Select(id => id.Value).Order());
        Assert.All(lines, line => Assert.True(context.TraceIds.DescendsFrom(result.TraceId, line.TraceId)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void OneIneligibleNeighbourPreventsPartialMerge(int sign)
    {
        using var thresholds = new PairMinScoreScope(-100, 7);
        DimLine[] parents = [Line(10, 0), Line(11, 0), Line(12, 0)];
        Assert.Single(RoomLineMerger.MergeAcrossRooms(parents, Context(new())));
        DimLine blocker = Line(13, 0, sign, 100) with { ReferenceFaces = [], Rooms = [] };
        DimLine[] lines = [.. parents, blocker];
        Assert.Equal(4, RoomLineMerger.MergeAcrossRooms(lines, Context(new())).Count);
        Assert.Equal(4, RoomLineMerger.MergeAcrossRoomsExhaustively(lines, Context(new())).Count);
    }
}

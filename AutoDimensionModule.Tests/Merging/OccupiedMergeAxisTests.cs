using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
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
        using var thresholds = new PairMinScoreScope(-100, 7.0 / 9);
        DimLine[] parents = [Line(10, 0), Line(11, 0), Line(12, 0)];
        Assert.Single(RoomLineMerger.MergeAcrossRooms(parents, Context(new())));
        DimLine blocker = Line(13, 0, sign, 100) with { ReferenceFaces = [], Rooms = [], IsPerimeter = true };
        DimLine[] lines = [.. parents, blocker];
        Assert.Equal(4, RoomLineMerger.MergeAcrossRooms(lines, Context(new())).Count);
        Assert.Equal(4, RoomLineMerger.MergeAcrossRoomsExhaustively(lines, Context(new())).Count);
    }

    [Fact]
    public void DiagonalAxisAcceptsReversedCoordinatesButRejectsDivergingEndpoints()
    {
        var along = new Autodesk.Revit.DB.XYZ(0.6, 0.8, 0);
        var normal = new Autodesk.Revit.DB.XYZ(-0.8, 0.6, 0);
        DimLine first = Line(11, 300, length: 5000) with { Direction = along, ShiftNormal = normal };
        DimLine reversed = first with
        {
            Direction = along.Negate(), ShiftNormal = normal.Negate(), PerpOffset = -first.PerpOffset,
            AlongMin = -first.AlongMax, AlongMax = 0,
        };
        Assert.True(RoomLineMerger.OverlapsAxis(first.Span, reversed));
        double angle = 0.00001;
        DimLine tilted = Line(12, 0, length: 5000) with
        {
            Direction = new(Math.Cos(angle), Math.Sin(angle), 0),
            ShiftNormal = new(-Math.Sin(angle), Math.Cos(angle), 0),
        };
        Assert.False(RoomLineMerger.OverlapsAxis(Line(13, 0).Span, tilted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtensionRechecksEarlierNeighboursAndPublishesOnlyCompleteGroups(bool canFinish)
    {
        DimLine first = Line(10, 0, length: 1000);
        DimLine extension = Line(11, 0, length: 2000) with { AlongMin = Mm(800) };
        DimLine last = Line(12, 0, -1, 3000) with { AlongMin = Mm(1900) };
        DimLine hidden = Line(13, 0) with { Weight = BoundaryWeight.Invisible };
        bool accepted = RoomLineMerger.TryCompleteAxis(first, [last, hidden, extension], Join, out var steps);
        Assert.Equal(canFinish, accepted);
        Assert.Equal(canFinish ? new[] { 11, 12 } : Array.Empty<int>(), steps.Select(step => step.Other.TraceId));

        DimLine? Join(DimLine current, DimLine other, DimLine[] rest)
        {
            Assert.NotSame(hidden, other);
            Assert.DoesNotContain(other, rest);
            return other == last && !canFinish ? null : current with { AlongMax = other.AlongMax };
        }
    }

    [Fact]
    public void TrialIndexMatchesRebuildingWithInterleavedSurvivors()
    {
        using var thresholds = new PairMinScoreScope(-100, -100);
        var random = new Random(129);
        for (int sample = 0; sample < 16; sample++)
        {
            DimLine[] input = [.. Enumerable.Range(10, 7).Select(id =>
                Line(id, id % 2 == 0 ? 0 : random.Next(4000, 9500), id % 4 == 0 ? -1 : 1, random.Next(900, 5000)))];
            var full = RoomLineMerger.MergeAcrossRoomsExhaustively(input, Context(new()));
            var fast = RoomLineMerger.MergeAcrossRooms(input, Context(new()));
            Assert.Contains(fast, line => line.OwnBoundaryElementIds.Count >= 4);
            Assert.Equal(Describe(full), Describe(fast));
        }

        static string[] Describe(IEnumerable<DimLine> lines) => [.. lines.Select(line =>
            $"{line.AlongMin:R}|{line.AlongMax:R}|{line.PerpOffset:R}|{line.ShiftNormal.Y}|{line.Score?.Total:R}|{string.Join(',', line.OwnBoundaryElementIds.Select(id => id.Value).Order())}").Order()];
    }
}

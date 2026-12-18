using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.SharedFaceMergerTests;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class ProcessingAxisTests
{
    [Fact]
    public void Stage09CannotAbsorbALineOutsideTheRoom()
    {
        RoomRef room = new(new ElementId(1), 20);
        DimLine winner = Line(10, 0, length: 4000) with { Rooms = [room], Score = new DimLineScore(1, 0, 1000) };
        DimLine loser = Line(11, -1000, -1, 4000) with { Rooms = [room], Score = new DimLineScore(0, 0, 1000) };
        DimLine outside = Line(12, 0, -1);
        Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines([winner, loser], Context(new())));
        Assert.Equal(2, RoomBoundaryFilter.FilterSmallRoomLines([winner, loser], Context(new()),
            joined => RoomLineMerger.OverlapsAxis(joined.Span, outside)).Count);
    }

    [Theory]
    [InlineData(12, 1)]
    [InlineData(12, -1)]
    [InlineData(13, 1)]
    [InlineData(13, -1)]
    public void RetainedMergeCannotLeaveAnOverlappingChain(int stage, int sign)
    {
        using var thresholds = new PairMinScoreScope(-100, -100);
        var context = CreateContext([]);
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = Chain(context, 12, 0, 1500, 3500, ["B", "C"]);
        // Both ends are inside existing measured segments. Taking this chain would split them.
        DimLine blocked = Chain(context, 13, 0, 500, 2500, ["D", "E"]) with { ShiftNormal = new XYZ(0, sign, 0) };
        var lines = new List<DimLine> { first, second, blocked };
        RunLines result = stage == 12 ? MergeLines(context, lines)
            : FinalCollinearMerge.Run(context, RunLines.FromLines(lines), []);
        Assert.Equal(3, result.Rooms.Count);
        Assert.Equal(4, context.Scoring.TraceIds.Allocate());
    }

    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    public void RetainedMergeCanIncludeAllCompatibleChains(int stage)
    {
        using var thresholds = new PairMinScoreScope(-100, -100);
        var context = CreateContext([]);
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = Chain(context, 12, 0, 1500, 3500, ["B", "C"]);
        DimLine third = Chain(context, 13, 0, 1500, 3500, ["B", "C"]);
        var lines = new List<DimLine> { first, second, third };
        if (stage == 12)
        {
            Assert.True(SharedFaceMerger.TryMergeLine(new(context), lines, 0));
        }
        else
        {
            lines = FinalCollinearMerge.Run(context, RunLines.FromLines(lines), []).Rooms.ToList();
        }

        DimLine joined = Assert.Single(lines);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.All(new[] { first, second, third }, parent =>
            Assert.True(context.Scoring.TraceIds.DescendsFrom(joined.TraceId, parent.TraceId)));
    }
}

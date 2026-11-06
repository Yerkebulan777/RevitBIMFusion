using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class LargeRoomInsulationTests
{
    [Fact]
    public void RemovesOwnAndAdoptedInsulationAndRefreshesWeightAndScore()
    {
        View view = WeightedView();
        DimLine line = RoomLine(10) with
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(3)],
            Adopted = new Dictionary<long, string> { [2] = "probe", [4] = "reach" },
            DimensionElementIds = [1, 2, 3, 4],
            StrippedIds = [1, 2, 3, 4],
        };

        DimLine cleaned = Apply(line, view);

        Assert.Equal([3L], cleaned.OwnBoundaryElementIds.Select(static id => id.Value));
        Assert.Equal(new Dictionary<long, string> { [4] = "reach" }, cleaned.Adopted);
        Assert.Equal(BoundaryWeight.Brickwork, cleaned.Weight);
        Assert.Equal(3L, cleaned.HostId);
        Assert.Equal("кладка", cleaned.WeightWhy);
        Assert.NotNull(cleaned.Score);
        DimLineScore expected = cleaned.WithScore([], 0).Score!.Value;
        Assert.Equal(expected.Gap, cleaned.Score!.Value.Gap);
        Assert.Equal(expected.OwnWall, cleaned.Score!.Value.OwnWall);
        Assert.Equal(expected.Area, cleaned.Score!.Value.Area);
        Assert.Equal(expected.MeanDensity, cleaned.Score!.Value.MeanDensity);
        Assert.Equal(expected.Density, cleaned.Score!.Value.Density);
        Assert.Equal(expected.Collision, cleaned.Score!.Value.Collision);
        Assert.Equal([3L, 4L], cleaned.DimensionElementIds);
        Assert.Equal([3L, 4L], cleaned.StrippedIds);
        Assert.Equal(line.Span, cleaned.Span);
        Assert.Equal(line.TraceId, cleaned.TraceId);
        Assert.Same(line.Rooms, cleaned.Rooms);
        Assert.Same(line.Chords, cleaned.Chords);
    }

    [Fact]
    public void UsesAdoptedWeightWhenNoOwnIdsRemain()
    {
        DimLine line = RoomLine(10) with
        {
            OwnBoundaryElementIds = [new ElementId(1)],
            Adopted = new Dictionary<long, string> { [4] = "reach" },
        };

        DimLine cleaned = Apply(line, WeightedView());

        Assert.Empty(cleaned.OwnBoundaryElementIds);
        Assert.Equal(BoundaryWeight.Auxiliary, cleaned.Weight);
        Assert.Equal(4L, cleaned.HostId);
        Assert.Equal("бетон", cleaned.WeightWhy);
    }

    [Fact]
    public void OnlyInsulationLeavesInvisibleLineWithoutHostOrFallbackIds()
    {
        DimLine line = RoomLine(10) with
        {
            OwnBoundaryElementIds = [new ElementId(1)],
            Adopted = new Dictionary<long, string> { [2] = "probe" },
        };

        DimLine cleaned = Apply(line, WeightedView());

        Assert.Empty(cleaned.BoundaryElementIds);
        Assert.Empty(cleaned.StrippedIds);
        Assert.Equal(BoundaryWeight.Invisible, cleaned.Weight);
        Assert.Equal(0L, cleaned.HostId);
        Assert.Empty(cleaned.WeightWhy);
        Assert.NotNull(cleaned.Score);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CleanupPreservesGridIdsWithoutUsingTheirWeight(bool ownGrid, bool keepWall)
    {
        View view = WeightedView();
        var gridId = new ElementId(41);
        view.Document.Elements[gridId] = new Grid();
        view.Document.Elements[new ElementId(3)] = new WeightedBoundaryElement(BoundaryWeight.RoomHole, "отверстие");
        DimLine line = RoomLine(10) with
        {
            OwnBoundaryElementIds = ownGrid ? [new ElementId(1), gridId] : [new ElementId(1)],
            Adopted = ownGrid ? new Dictionary<long, string>() : new Dictionary<long, string> { [41] = "reach" },
            DimensionElementIds = [1, 41],
        };
        if (keepWall)
        {
            line = line.WithAdopted([new ElementId(3)], "probe");
        }

        DimLine cleaned = Apply(line, view);

        Assert.Contains(gridId, cleaned.BoundaryElementIds);
        Assert.Contains(41L, cleaned.DimensionElementIds);
        Assert.DoesNotContain(new ElementId(1), cleaned.BoundaryElementIds);
        Assert.Equal(keepWall ? BoundaryWeight.RoomHole : BoundaryWeight.Invisible, cleaned.Weight);
        Assert.Equal(keepWall ? 3L : 0L, cleaned.HostId);
        Assert.Equal(keepWall ? "отверстие" : string.Empty, cleaned.WeightWhy);
    }

    [Fact]
    public void DoesNotCleanAtKeepIdsMaxArea()
    {
        DimLine line = RoomLine(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2) with { OwnBoundaryElementIds = [new ElementId(1), new ElementId(3)] };

        DimLine kept = Apply(line, WeightedView());

        Assert.Equal(line.OwnBoundaryElementIds, kept.OwnBoundaryElementIds);
        Assert.Equal(BoundaryWeight.Insulation, kept.Weight);
    }

    [Fact]
    public void CleansImmediatelyAboveKeepIdsMaxArea()
    {
        DimLine line = RoomLine(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2 + 0.001) with { OwnBoundaryElementIds = [new ElementId(1), new ElementId(3)] };

        DimLine cleaned = Apply(line, WeightedView());

        Assert.Equal([3L], cleaned.BoundaryElementIds.Select(static id => id.Value));
        Assert.Equal(BoundaryWeight.Brickwork, cleaned.Weight);
    }

    [Fact]
    public void NonInsulationLineIsUnchanged()
    {
        DimLine line = RoomLine(10) with
        {
            Weight = BoundaryWeight.Auxiliary,
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(4)],
        };

        Assert.Same(line, Apply(line, WeightedView()));
    }

    [Fact]
    public void PerimeterIsUnchanged()
    {
        DimLine line = RoomLine(10) with { Rooms = [], OwnBoundaryElementIds = [new ElementId(1)] };

        Assert.Same(line, Apply(line, WeightedView()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanupKeepsPreviousHostAtEqualWeight(bool reverseIds)
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        long[] ids = reverseIds ? [5, 3, 1] : [1, 3, 5];
        DimLine line = RoomLine(10) with
        {
            HostId = 5,
            OwnBoundaryElementIds = [.. ids.Select(static id => new ElementId(id))],
        };

        DimLine cleaned = Apply(line, view);

        Assert.Equal(BoundaryWeight.Brickwork, cleaned.Weight);
        Assert.Equal(5L, cleaned.HostId);
        Assert.Equal("кладка 5", cleaned.WeightWhy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanupChoosesLowestHostWhenPreviousHostIsRemoved(bool reverseIds)
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        long[] ids = reverseIds ? [5, 3, 1] : [1, 3, 5];
        DimLine line = RoomLine(10) with { OwnBoundaryElementIds = [.. ids.Select(static id => new ElementId(id))] };

        DimLine cleaned = Apply(line, view);

        Assert.Equal(BoundaryWeight.Brickwork, cleaned.Weight);
        Assert.Equal(3L, cleaned.HostId);
        Assert.Equal("кладка", cleaned.WeightWhy);
    }

    [Theory]
    [InlineData(false, 5L, 5L)]
    [InlineData(true, 5L, 5L)]
    [InlineData(false, 0L, 3L)]
    [InlineData(true, 0L, 3L)]
    public void OrdinaryReweightUsesSameHostTieBreak(bool reverseIds, long previousHost, long expectedHost)
    {
        View view = WeightedView();
        view.Document.Elements[new ElementId(5)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка 5");
        long[] ids = reverseIds ? [5, 3] : [3, 5];
        DimLine line = RoomLine(10) with
        {
            Weight = BoundaryWeight.Brickwork,
            HostId = previousHost,
            Adopted = ids.ToDictionary(static id => id, static _ => "reach"),
        };

        DimLine weighted = line.WithBoundaryWeight(view);

        Assert.Equal(BoundaryWeight.Brickwork, weighted.Weight);
        Assert.Equal(expectedHost, weighted.HostId);
        string expectedWhy = expectedHost == 5 ? "кладка 5" : "кладка";
        Assert.Equal(expectedWhy, weighted.WeightWhy);
    }

    [Fact]
    public void OrdinaryReweightKeepsStickyWeightEvenWithoutHost()
    {
        DimLine line = RoomLine(10) with
        {
            HostId = 0,
            Adopted = new Dictionary<long, string> { [4] = "reach" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Same(line, weighted);
        Assert.Equal(BoundaryWeight.Insulation, weighted.Weight);
    }

    [Fact]
    public void PerimeterReweightStartsFromIdsRatherThanPreviousWeight()
    {
        DimLine line = RoomLine(10) with
        {
            Rooms = [],
            Adopted = new Dictionary<long, string> { [4] = "contour" },
        };

        DimLine weighted = line.WithBoundaryWeight(WeightedView());

        Assert.Equal(BoundaryWeight.Auxiliary, weighted.Weight);
        Assert.Equal(4L, weighted.HostId);
        Assert.Equal("бетон", weighted.WeightWhy);
    }

    private static View WeightedView()
    {
        var view = new View();
        view.Document.Elements[new ElementId(1)] = new WeightedBoundaryElement(BoundaryWeight.Insulation, "прослойка");
        view.Document.Elements[new ElementId(2)] = new WeightedBoundaryElement(BoundaryWeight.Insulation, "толщина");
        view.Document.Elements[new ElementId(3)] = new WeightedBoundaryElement(BoundaryWeight.Brickwork, "кладка");
        view.Document.Elements[new ElementId(4)] = new WeightedBoundaryElement(BoundaryWeight.Auxiliary, "бетон");
        return view;
    }

    private static DimLine RoomLine(double areaM2)
    {
        double areaFtSq = areaM2 / UnitManager.FootSqToMeterSq(1);
        return new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 10, 2, [new RoomRef(new ElementId(10), areaFtSq, XYZ.Zero)])
        {
            Weight = BoundaryWeight.Insulation,
            HostId = 1,
            WeightWhy = "прослойка",
            TraceId = 11,
        };
    }

    private static DimLine Apply(DimLine line, View view)
    {
        List<DimLine> result = RoomBoundaryFilter.FilterSmallRoomLines([line], new DimLineContext(view, new DimensionReferenceCounter(), [], [], new TraceIds()));
        return Assert.Single(result);
    }
}

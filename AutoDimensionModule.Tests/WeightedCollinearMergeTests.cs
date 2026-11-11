using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class WeightedCollinearMergeTests : IDisposable
{
    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;
    private readonly double _savedPair = DimensionThresholds.MergePairMinScore;
    private readonly double _savedMergeMaxPerp = DimensionThresholds.MergeMaxPerpMm;

    public WeightedCollinearMergeTests()
    {
        DimensionThresholds.MergeLineMinScore = -10;
        DimensionThresholds.MergePairMinScore = -10;
    }

    public void Dispose()
    {
        DimensionThresholds.MergeLineMinScore = _savedLine;
        DimensionThresholds.MergePairMinScore = _savedPair;
        DimensionThresholds.MergeMaxPerpMm = _savedMergeMaxPerp;
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 3000, 1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 3001, 1, 2)]
    [InlineData((int)BoundaryWeight.Insulation, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 3000, 1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 3001, 1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 3000, 1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 3001, 1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 3000, 1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 3001, 1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1501, -1, 2)]
    public void CommonLimitHalvesForOpposedNormalsRegardlessOfWeight(int weightValue, double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, (BoundaryWeight)weightValue), Line(2, (BoundaryWeight)weightValue, offsetMm, normal)).Count);

    [Theory]
    [InlineData(3000, 1, 1)]
    [InlineData(3001, 1, 2)]
    [InlineData(1500, -1, 1)]
    [InlineData(1501, -1, 2)]
    public void SharedRoomDoesNotAlterUnifiedMergeLimit(double offsetMm, int normal, int count)
    {
        RoomRef room = new(new ElementId(101), 100);
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [room] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [room] }).Count);
    }

    [Theory]
    [InlineData(3000, 1)]
    [InlineData(3001, 2)]
    public void MixedWeightUsesUnifiedCommonLimit(double offsetMm, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Brickwork, offsetMm)).Count);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void ZeroCommonLimitOnlyMergesOnSameAxis(double offsetMm, int count)
    {
        DimensionThresholds.MergeMaxPerpMm = 0;
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)).Count);
    }

    [Theory]
    [InlineData(3000, 1, 1)]
    [InlineData(3001, 1, 2)]
    [InlineData(1500, -1, 1)]
    [InlineData(1501, -1, 2)]
    public void LinesWithoutRoomsUseSameUnifiedLimit(double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [] }).Count);

    [Theory]
    [InlineData(30, 2)]
    [InlineData(31, 2)]
    [InlineData(40, 2)]
    public void FiftyMmWallExceptionDoesNotSkipScoreMinimum(double offsetMm, int count)
    {
        DimensionThresholds.MergeMaxPerpMm = 60;
        DimensionThresholds.MergeLineMinScore = 100;
        PlanWallAxes.Axis wall = new(new XYZ(0, UnitManager.MmToFoot(90), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, 99);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds());
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms([Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)], context).Count);
    }
    private static List<DimLine> Merge(DimLine first, DimLine second)
        => RoomLineMerger.MergeAcrossRooms([first, second], new(new View(), new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) }, [], [], new TraceIds()));

    private static DimLine Line(int id, BoundaryWeight weight, double offsetMm = 0, int normal = 1) => new(new XYZ(1, 0, 0), new XYZ(0, normal, 0), UnitManager.MmToFoot((id - 1) * 1000), UnitManager.MmToFoot(id * 1000), UnitManager.MmToFoot(offsetMm * normal), [])
    {
        Rooms = [new(new ElementId(100 + id), 100)],
        TraceId = id,
        Weight = weight,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}

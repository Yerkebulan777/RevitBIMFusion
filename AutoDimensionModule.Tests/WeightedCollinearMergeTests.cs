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
    private readonly double _savedScore = DimensionThresholds.MergeMinScore;
    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;
    private readonly double _savedPair = DimensionThresholds.MergePairMinScore;
    private readonly double _savedInsulation = DimensionThresholds.InsulationMergePerpMm;

    public WeightedCollinearMergeTests() => DimensionThresholds.MergeMinScore = 100;

    public void Dispose()
    {
        DimensionThresholds.MergeMinScore = _savedScore;
        DimensionThresholds.MergeLineMinScore = _savedLine;
        DimensionThresholds.MergePairMinScore = _savedPair;
        DimensionThresholds.InsulationMergePerpMm = _savedInsulation;
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 500, 1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 501, 1, 2)]
    [InlineData((int)BoundaryWeight.Insulation, 250, -1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 251, -1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 750, 1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 751, 1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 375, -1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 376, -1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 1000, 1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 1001, 1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 500, -1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 501, -1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1500, 1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1501, 1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 750, -1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 751, -1, 2)]
    public void CollinearLimitUsesWeightAndHalvesAfterShift(int weightValue, double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, (BoundaryWeight)weightValue), Line(2, (BoundaryWeight)weightValue, offsetMm, normal)).Count);

    [Theory]
    [InlineData(1250, 1, 1)]
    [InlineData(1251, 1, 2)]
    [InlineData(625, -1, 1)]
    [InlineData(626, -1, 2)]
    public void SharedRoomBonusPrecedesShiftAndReduction(double offsetMm, int normal, int count)
    {
        RoomRef room = new(new ElementId(101), 100, XYZ.Zero);
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [room] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [room] }).Count);
    }

    [Theory]
    [InlineData(750, 1)]
    [InlineData(751, 2)]
    public void MixedWeightUsesAverageBeforeHalving(double offsetMm, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Brickwork, offsetMm)).Count);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void ZeroCommonLimitOnlyMergesOnSameAxis(double offsetMm, int count)
    {
        DimensionThresholds.InsulationMergePerpMm = 0;
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)).Count);
    }

    [Theory]
    [InlineData(1250, 1, 1)]
    [InlineData(1251, 1, 2)]
    [InlineData(625, -1, 1)]
    [InlineData(626, -1, 2)]
    public void BothLinesWithoutRoomsGetSameBonusAsSharedRoom(double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [] }).Count);

    [Theory]
    [InlineData(1000, 1, 1)]
    [InlineData(1001, 1, 2)]
    [InlineData(500, -1, 1)]
    [InlineData(501, -1, 2)]
    public void OnlyOneLineWithoutRoomsGetsNoBonus(double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal)).Count);
    [Theory]
    [InlineData(2500, 1, 1)]
    [InlineData(2501, 1, 2)]
    [InlineData(1250, -1, 1)]
    [InlineData(1251, -1, 2)]
    public void BothLinesWithoutRoomsGetBonusForFullCombinedLimit(double offsetMm, int normal, int count)
    {
        // Проверяется только предел |Δperp|: счёт (сумма и минимум пары) отключён.
        DimensionThresholds.MergeMinScore = 0;
        DimensionThresholds.MergeLineMinScore = 0;
        DimensionThresholds.MergePairMinScore = 0;
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [] }).Count);
    }
    [Theory]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(40, 2)]
    public void FiftyMmWallExceptionDoesNotExemptPairsOutsideHalfLimit(double offsetMm, int count)
    {
        DimensionThresholds.InsulationMergePerpMm = 60;
        PlanWallAxes.Axis wall = new(new XYZ(0, UnitManager.MmToFoot(90), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, 99);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds());
        Assert.Equal(count, RoomLineMerger.Merge([Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)], context).Count);
    }
    private static List<DimLine> Merge(DimLine first, DimLine second)
        => RoomLineMerger.Merge([first, second], new(new View(), new DimensionReferenceCounter(), [], [], new TraceIds()));

    private static DimLine Line(int id, BoundaryWeight weight, double offsetMm = 0, int normal = 1) => new(new XYZ(1, 0, 0), new XYZ(0, normal, 0), UnitManager.MmToFoot((id - 1) * 1000), UnitManager.MmToFoot(id * 1000), UnitManager.MmToFoot(offsetMm * normal), [])
    {
        Rooms = [new(new ElementId(100 + id), 100, XYZ.Zero)],
        TraceId = id,
        Weight = weight,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}
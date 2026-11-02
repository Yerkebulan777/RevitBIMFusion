using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisScoreTests
{
    [Theory]
    [InlineData(100, 0, 1)]
    [InlineData(100, 0.5, 1)]
    [InlineData(100, 1, 1)]
    [InlineData(1560, 0, 1)]
    [InlineData(1560, 0.5, 1)]
    [InlineData(1560, 1, 1)]
    [InlineData(100, 0, -1)]
    [InlineData(100, 0.5, -1)]
    [InlineData(100, 1, -1)]
    public void ChoosesPositionByItsOwnPackingScore(double gap, double fraction, int sign)
    {
        using var pairMin = new PairMinScoreScope();
        double target = gap * fraction;
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Math.Abs(UnitManager.FootToWholeMm(line.PerpOffset) - target) < 1 ? 1 : -1),
        };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(7009805, 0, sign), Line(7009807, gap, sign)], Context(references)));
        Assert.Equal(target, UnitManager.FootToWholeMm(merged.PerpOffset));
        Assert.Equal(target == 0 ? 1 : sign, merged.ShiftNormal.Y, 6);
        Assert.Equal([7009805L, 7009807L], merged.OwnBoundaryElementIds.Select(id => id.Value).Order());
    }

    [Theory]
    [InlineData(0, 0, 0, null)]
    [InlineData(-0.1, 0, 0, null)]
    [InlineData(-0.1, 0, -0.1, 50)]
    [InlineData(0, 0, -0.1, null)]
    public void PositionTiesCompareToBestAndEqualAxesStillMerge(double far, double middle, double near, int? expected)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, UnitManager.FootToWholeMm(line.PerpOffset) switch
            {
                100 => 1 + far,
                50 => 1 + middle,
                _ => 1 + near,
            }),
        };
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 100)], Context(references));
        if (expected is int position)
        {
            Assert.Equal(position, UnitManager.FootToWholeMm(Assert.Single(result).PerpOffset));
        }
        else
        {
            Assert.Single(result);
        }
    }

    [Fact]
    public void MergePrefersMoreDepthAheadOfItsShiftNormal()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, 0) };
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(-4500), 0), XYZ.BasisX, Mm(900), 0),
            new(new XYZ(0, Mm(3000), 0), XYZ.BasisX, Mm(900), 0),
        ];
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 0)], Context(references, walls)));
        Assert.Equal(-1, merged.ShiftNormal.Y, 9);
        Assert.Equal(0.9829722808, merged.Score!.Value.Proportion, 9);
    }

    internal static PairTextPacking.Result F(DimLine line, double value)
    {
        double gapMm = 250 + (Math.Max(-1, Math.Min(1, value)) + 1) * 250;
        return new(1, value) { Space = new(1 + gapMm / 304.8, 1, null) };
    }

    internal static DimLine Line(int id, double offset, int sign = 1, double length = 900)
        => new(XYZ.BasisX, new XYZ(0, sign, 0), 0, Mm(length), Mm(offset), [new(new ElementId(100), 100, XYZ.Zero)])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
            ReferenceFaces = [new FaceKey(900, 0, 0, 0)],
        };

    internal static DimLineContext Context(DimensionReferenceCounter references, IReadOnlyList<PlanWallAxes.Axis>? walls = null,
        IReadOnlyList<PlanWallAxes.Axis>? own = null) => new(new View(), references, own ?? [], walls ?? [], new TraceIds());

    internal static double Mm(double value) => UnitManager.MmToFoot(value);
}

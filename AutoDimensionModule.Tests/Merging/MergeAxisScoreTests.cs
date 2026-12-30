using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisScoreTests
{
    [Theory]
    [InlineData(100, 1)]
    [InlineData(1560, 1)]
    [InlineData(100, -1)]
    public void MergedLinePreservesOwnBoundaryElementIdsAcrossSides(double gap, int sign)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLine first = Line(7009805, 0, sign);
        DimLine second = Line(7009807, gap, sign) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter())));

        Assert.Equal([7009805L, 7009807L], merged.OwnBoundaryElementIds.Select(id => id.Value).Order());
        Assert.Equal(sign, merged.ShiftNormal.Y, 9);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TextPackingDoesNotSteerThePosition(double nearMargin)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Position(line) == 0 ? nearMargin : -nearMargin),
        };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 100)], Context(references)));
        Assert.Equal(50, Position(merged));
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
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, sign: 1), Line(2, 0, sign: -1)], Context(references, walls)));
        Assert.Equal(-1, merged.ShiftNormal.Y, 9);
        Assert.Equal(0.8472135955, merged.Score!.Value.Proportion, 8);
    }

    internal static PairTextPacking.Result F(DimLine line, double value)
        => new(1, value);

    internal static DimLine Line(int id, double offset, int sign = 1, double length = 900)
        => new(XYZ.BasisX, new XYZ(0, sign, 0), 0, Mm(length), Mm(offset), [new(new ElementId(100), 100)])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [id] = new(BoundaryWeight.Brickwork, "вес") },
            ReferenceFaces = [new FaceKey(900, 0, 0, 0)],
        };

    internal static DimLineContext Context(DimensionReferenceCounter references, IReadOnlyList<PlanWallAxes.Axis>? walls = null,
        IReadOnlyList<PlanWallAxes.Axis>? own = null) => new(new View(), references, own ?? [], walls ?? [], new TraceIds());

    internal static double Position(DimLine line) => UnitManager.FootToWholeMm(line.PerpOffset);
}

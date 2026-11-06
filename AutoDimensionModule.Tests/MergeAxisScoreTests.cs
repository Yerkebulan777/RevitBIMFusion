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
    public void OffersEveryPositionWithBothNormals(double gap, double fraction, int sign)
    {
        double target = gap * fraction;
        List<DimLine> options = RoomLineMerger.ScoreMergeOptions(Line(7009805, 0, sign), Line(7009807, gap, sign), Context(new DimensionReferenceCounter()));
        Assert.Contains(options, line => Math.Abs(Position(line)) == target && line.ShiftNormal.Y > 0);
        Assert.Contains(options, line => Math.Abs(Position(line)) == target && line.ShiftNormal.Y < 0);
        Assert.All(options, line => Assert.Equal([7009805L, 7009807L], line.OwnBoundaryElementIds.Select(id => id.Value).Order()));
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
        Assert.Equal(0, Position(merged));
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
        Assert.Equal(0.8472135955, merged.Score!.Value.Proportion, 8);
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

    internal static double Position(DimLine line) => UnitManager.FootToWholeMm(line.PerpOffset);
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairPackingMergeTests
{
    [Theory]
    [InlineData(5.0 / 9, true)]
    [InlineData(5.0 / 9 + 0.000001, false)]
    public void PairUpperBoundEqualToMinimumStillMeasuresEveryAllowedAxis(double minimum, bool measured)
    {
        using var scope = new PairMinScoreScope(lineMin: -100);
        double previous = DimensionThresholds.MergePairMinScore;
        int mergedMeasurements = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    mergedMeasurements++;
                }

                return [];
            },
        };
        DimensionThresholds.MergePairMinScore = minimum;
        try
        {
            RoomLineMerger.MergeAcrossRooms([Line(1, 0, 1000), Line(2, 0, 1000)], Context(references));

            Assert.Equal(measured, mergedMeasurements > 0);
        }
        finally
        {
            DimensionThresholds.MergePairMinScore = previous;
        }
    }

    [Fact]
    public void ImpossiblePairScoreSkipsMergedGeometryAndTextMeasurements()
    {
        double previous = DimensionThresholds.MergePairMinScore;
        int mergedMeasurements = 0;
        int textMeasurements = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    mergedMeasurements++;
                }

                return [];
            },
            PackingResult = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    textMeasurements++;
                }

                return new(1, 1);
            },
        };
        DimensionThresholds.MergePairMinScore = 15;
        try
        {
            RoomLineMerger.MergeAcrossRooms([Line(1, 0, 1000), Line(2, 0, 1000)], Context(references));

            Assert.Equal(0, mergedMeasurements);
            Assert.Equal(0, textMeasurements);
        }
        finally
        {
            DimensionThresholds.MergePairMinScore = previous;
        }
    }


    [Theory]
    [InlineData(false, 1, 2000, 1000, 1618, "1")]
    [InlineData(false, -1, 2000, 1000, 1618, "1")]
    [InlineData(true, 1, 2000, 1000, 1618, "1")]
    [InlineData(true, -1, 2000, 1000, 1618, "1")]
    [InlineData(false, 1, 4000, 1000, 1618, "1")] // Even a long parent axis can face the larger gap after selection.
    [InlineData(false, 1, 2000, 1618, 1000, "1")]
    [InlineData(false, 1, 2000, 1000, 1000, "0")]
    [InlineData(false, 1, 2000, 1000, 0, "0")]
    public void MergeProportionUsesPositionBetweenWalls(bool vertical, int side, double lengthMm, double forwardMm, double backwardMm, string expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        XYZ direction = vertical ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0);
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double offsetMm) => new(direction * -10 + normal * UnitManager.MmToFoot(offsetMm), direction, 100, 0);
        PlanWallAxes.Axis[] walls = backwardMm > 0 ? [Wall(forwardMm), Wall(-backwardMm)] : [Wall(forwardMm)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());
        DimLine first = Line(1, 0, lengthMm / 2) with { Direction = direction, ShiftNormal = normal };
        DimLine second = Line(2, lengthMm / 2, lengthMm) with { Direction = direction, ShiftNormal = normal.Negate() };

        DimLineJournal.Lines.Clear();
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.Equal(expected, DimLineScore.FormatValue(Assert.IsType<DimLineScore>(merged.Score).Proportion));
    }

    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(false, -1, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, -1, false)]
    [InlineData(false, 1, true)]
    public void MergeProportionUsesMeanDepthOverWholeLine(bool vertical, int side, bool openHalf)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        XYZ direction = vertical ? XYZ.BasisY : XYZ.BasisX;
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double fromMm, double toMm, double depthMm) => new(
            direction * UnitManager.MmToFoot(fromMm) + normal * UnitManager.MmToFoot(depthMm),
            direction, UnitManager.MmToFoot(toMm - fromMm), 0);
        PlanWallAxes.Axis[] walls = openHalf
            ? [Wall(0, 1000, 500), Wall(0, 2000, -8495)]
            : [Wall(0, 1000, 500), Wall(1000, 2000, 1500), Wall(0, 2000, -1618)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());
        DimLine first = Line(1, 0, 1000) with { Direction = direction, ShiftNormal = normal };
        DimLine second = Line(2, 1000, 2000) with { Direction = direction, ShiftNormal = normal.Negate() };

        DimLineJournal.Lines.Clear();
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.Equal(openHalf ? "0.46" : "0.69", DimLineScore.FormatValue(Assert.IsType<DimLineScore>(merged.Score).Proportion));
    }
    private static DimLineContext Context(DimensionReferenceCounter references) => new(new View(), references, [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to)
    {
        double alongMin = UnitManager.MmToFoot(from);
        double alongMax = UnitManager.MmToFoot(to);
        return new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, 0, [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
        };
    }
}

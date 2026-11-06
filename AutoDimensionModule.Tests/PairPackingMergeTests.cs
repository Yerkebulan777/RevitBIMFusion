using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairPackingMergeTests
{
    [Theory]
    [InlineData(6, true)]
    [InlineData(6.000001, false)]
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
    [InlineData(200, -1)]
    [InlineData(250, -1)]
    [InlineData(500, 0)]
    [InlineData(750, 1)]
    [InlineData(1000, 1)]
    public void AbsoluteMarginScalesBetweenConfiguredBuffers(double gapMm, double expected)
    {
        PairTextPacking.Result result = Text(gapMm, 1, 1);
        Assert.Equal(expected, PairTextPacking.CalculateAbsoluteMargin(result), 9);
    }

    [Fact]
    public void AbsoluteMarginIsZeroWithoutSpace()
    {
        var result = new PairTextPacking.Result(1, 1);
        Assert.Equal(-1, PairTextPacking.CalculateAbsoluteMargin(result));
    }

    [Fact]
    public void BufferCapCanBeAdjustedViaSettings()
    {
        double previous = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMaxMm = 1250;
            PairTextPacking.Result atOldCap = Text(750, 1, 1);
            Assert.Equal(0, PairTextPacking.CalculateAbsoluteMargin(atOldCap), 9);
            PairTextPacking.Result atNewCap = Text(1250, 1, 1);
            Assert.Equal(1, PairTextPacking.CalculateAbsoluteMargin(atNewCap), 9);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMaxMm = previous;
        }
    }

    [Fact]
    public void BufferMinCanBeAdjustedViaSettings()
    {
        double previous = DimensionThresholds.PairWallBufferMinMm;
        try
        {
            DimensionThresholds.PairWallBufferMinMm = 350;
            PairTextPacking.Result atOldMin = Text(250, 1, 1);
            Assert.Equal(-1, PairTextPacking.CalculateAbsoluteMargin(atOldMin), 9);
            PairTextPacking.Result atMid = Text(550, 1, 1);
            Assert.Equal(0, PairTextPacking.CalculateAbsoluteMargin(atMid), 9);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = previous;
        }
    }

    [Fact]
    public void InvertedBuffersDegradeToNeutralMargin()
    {
        double previousMin = DimensionThresholds.PairWallBufferMinMm;
        double previousMax = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMinMm = 800;
            DimensionThresholds.PairWallBufferMaxMm = 400;
            PairTextPacking.Result sample = Text(600, 1, 1);
            Assert.Equal(0, PairTextPacking.CalculateAbsoluteMargin(sample), 9);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = previousMin;
            DimensionThresholds.PairWallBufferMaxMm = previousMax;
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, -1)]
    [InlineData(true, 1)]
    [InlineData(true, -1)]
    public void AbsoluteMarginMeasuresSpaceAlongTheShiftNormalDirection(bool vertical, int side)
    {
        XYZ direction = vertical ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0);
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double offsetMm) => new(direction * -10 + normal * UnitManager.MmToFoot(offsetMm), direction, 100, 0);
        var forwardContext = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Wall(500), Wall(-10000)], new TraceIds());
        var backwardContext = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Wall(10000), Wall(-500)], new TraceIds());

        DimLine line = Line(1, 0, 2000) with { Direction = direction, ShiftNormal = normal };
        DimLine forward = forwardContext.PrepareAndScoreLine(line);
        DimLine backward = backwardContext.PrepareAndScoreLine(line);

        Assert.Equal(-0.16, forward.Score!.Value.TextMargin, 9);
        Assert.Equal(1, backward.Score!.Value.TextMargin, 9);
    }

    private static PairTextPacking.Result Text(double gapMm, int rows, double density)
        => new(rows, density) { Space = new(gapMm / 304.8 + 1, 1, null) };

    [Fact]
    public void OwnWallsAreExcludedFromTextMarginObstacles()
    {
        static PlanWallAxes.Axis Box(long host) => new(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(100), host);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Box(1), Box(2)], new TraceIds());

        DimLine measured = context.PrepareAndScoreLine(Line(1, 0, 2000) with { OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)] });
        Assert.Equal(1, measured.Score!.Value.TextMargin);
    }

    [Theory]
    [InlineData(false, 1, 2000, 1000, 1618, "1")]
    [InlineData(false, -1, 2000, 1000, 1618, "1")]
    [InlineData(true, 1, 2000, 1000, 1618, "1")]
    [InlineData(true, -1, 2000, 1000, 1618, "1")]
    [InlineData(false, 1, 4000, 1000, 1618, "1")]
    [InlineData(false, 1, 2000, 1618, 1000, "1")]
    [InlineData(false, 1, 2000, 1000, 1000, "0")]
    [InlineData(false, 1, 2000, 1000, 0, "0")]
    public void MergeProportionUsesPositionBetweenWalls(bool vertical, int side, double lengthMm, double forwardMm, double backwardMm, string expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        XYZ direction = vertical ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0);
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double offsetMm) => new(direction * -10 + normal * UnitManager.MmToFoot(offsetMm), direction, 100, 0);
        PlanWallAxes.Axis[] walls = backwardMm > 0 ? [Wall(forwardMm), Wall(-backwardMm)] : [Wall(forwardMm)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());
        DimLine first = Line(1, 0, lengthMm / 2) with { Direction = direction, ShiftNormal = normal };
        DimLine second = Line(2, lengthMm / 2, lengthMm) with { Direction = direction, ShiftNormal = normal };

        DimLineJournal.Lines.Clear();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains("prop=" + expected + " + len="));
    }

    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(false, -1, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, -1, false)]
    [InlineData(false, 1, true)]
    public void MergeProportionUsesMeanDepthOverWholeLine(bool vertical, int side, bool openHalf)
    {
        using var pairMin = new PairMinScoreScope();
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
        DimLine second = Line(2, 1000, 2000) with { Direction = direction, ShiftNormal = normal };

        DimLineJournal.Lines.Clear();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains("prop=1 + len="));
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

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisStepRuleTests
{
    [Theory]
    [InlineData(12000, -1600, 0)] // A long dimension line 1100 mm ahead of the 500 mm midpoint: the clear parent axis wins over the ceiling score.
    // A line shorter than MergeFrontLineMinLengthMm only lowers Crowding. OwnWall favors the midpoint over a shift toward that line.
    [InlineData(400, -1600, 500)]
    [InlineData(12000, -1600, 500, 1)] // A line facing the same way as the pair (it could merge with it) is no obstacle.
    [InlineData(12000, 1600, 500)] // The same line behind the axis is no obstacle: the midpoint keeps its ceiling score.
    public void MidpointYieldsToClearParentAxisWhenDimensionLineIsCloseAhead(int aheadLengthMm, int aheadPerpMm, int expectedMm, int aheadNormalY = -1)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        RoomRef[] sharedRoom = [new(new ElementId(100), Mm(10000) * Mm(10000))];
        DimLine first = Line(1, 0, length: 6000) with
        {
            Rooms = sharedRoom,
            Weight = BoundaryWeight.Insulation,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [1] = new(BoundaryWeight.Insulation, "прослойка") },
        };
        DimLine second = Line(2, 1000, length: 6000) with
        {
            Rooms = sharedRoom,
            AlongMin = Mm(6000),
            AlongMax = Mm(12000),
            Weight = BoundaryWeight.Insulation,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [2] = new(BoundaryWeight.Insulation, "прослойка") },
        };
        DimLine ahead = new(XYZ.BasisX, new XYZ(0, aheadNormalY, 0), Mm(5000), Mm(5000 + aheadLengthMm), Mm(aheadPerpMm), [])
        {
            TraceId = 3,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(3)],
            ReferenceFaces = [new FaceKey(3, 0, 0, 0)],
        };
        PlanWallAxes.Axis frontWall = new(new XYZ(0, Mm(5000), 0), XYZ.BasisX, Mm(20000), 0, 100);
        PlanWallAxes.Axis backWall = new(new XYZ(0, Mm(-2273), 0), XYZ.BasisX, Mm(20000), 0, 101);
        PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(20000), 0, 1);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second, ahead], Context(new DimensionReferenceCounter(), [frontWall, backWall], [ownWall]));

        DimLine merged = Assert.Single(result, static line => line.OwnBoundaryElementIds.Any(id => id.Value == 1));
        Assert.Equal(expectedMm, Position(merged));
    }

    [Fact]
    public void Step1And2KeepMidpointWhenLineScoreReachesCeilingWithoutEvaluatingParentAxis()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        var measuredOffsetsMm = new List<double>();
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    measuredOffsetsMm.Add(Position(line));
                }

                return [];
            },
        };
        // Midpoint is 500 mm; its line gate reaches the 7-of-8 ceiling: roomless, Insulation, 12000 mm,
        // own wall under the midpoint, walls ahead/behind at the golden-ratio depths (own walls stay out of crowd probes),
        // so parent axes (0 mm and 1000 mm) must not be evaluated.
        RoomRef[] sharedRoom = [new(new ElementId(100), Mm(10000) * Mm(10000))];
        DimLine first = Line(1, 0, length: 6000) with
        {
            Rooms = sharedRoom,
            Weight = BoundaryWeight.Insulation,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [1] = new(BoundaryWeight.Insulation, "прослойка") },
        };
        DimLine second = Line(2, 1000, length: 6000) with
        {
            Rooms = sharedRoom,
            AlongMin = Mm(6000),
            AlongMax = Mm(12000),
            Weight = BoundaryWeight.Insulation,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [2] = new(BoundaryWeight.Insulation, "прослойка") },
        };
        PlanWallAxes.Axis frontWall = new(new XYZ(0, Mm(5000), 0), XYZ.BasisX, Mm(20000), 0, 100);
        PlanWallAxes.Axis backWall = new(new XYZ(0, Mm(-2273), 0), XYZ.BasisX, Mm(20000), 0, 101);
        PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(20000), 0, 1);

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(references, [frontWall, backWall], [ownWall])));

        Assert.Equal(500, Position(merged));
        // Only midpoint (500 mm) during merge + final RecalculateScore at 500 mm; never 0 mm or 1000 mm.
        Assert.All(measuredOffsetsMm, static offset => Assert.Equal(500, offset));
        Assert.Equal(2, measuredOffsetsMm.Count);
    }

    [Fact]
    public void Step3And4SwitchToHigherScoringParentAxisWhenMidpointScoreIsWorse()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            DimensionThresholds.PairOwnWallBestGapMm = 300;
            DimensionThresholds.PairOwnWallPenaltyGapMm = 301;
            // Line 1 (y=0) is right on its own wall (OwnWall=+1, higher initial score); Line 2 (y=1400) has high face density.
            // At midpoint y=700, OwnWall=-1 and Collinearity=-0.85 keep the line score far from the ceiling;
            // at Line 1's axis y=0, OwnWall=+1 outscores it, so Step 3-4 keeps y=0.
            DimLineMeasurement.Face[] denseFaces =
            [
                .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
            ];
            PlanWallAxes.Axis ownWall = new(XYZ.Zero, XYZ.BasisX, Mm(4000), 0, 1);
            DimLine better = Line(1, 0, length: 1000) with { ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
            DimLine worse = Line(2, 1400, length: 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000), ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
            var context = Context(new DimensionReferenceCounter
            {
                Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 1400 ? denseFaces : [],
            }, [], [ownWall]);

            DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([worse, better], context));

            Assert.Equal(0, Position(merged));
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Theory]
    [InlineData(999, 0)]
    [InlineData(1000, 100)]
    [InlineData(1999, 100)]
    [InlineData(2000, 200)]
    [InlineData(2999, 200)]
    [InlineData(3000, 300)]
    [InlineData(3999, 300)]
    [InlineData(4000, 400)]
    [InlineData(4999, 400)]
    [InlineData(5000, 500)]
    [InlineData(8000, 500)]
    public void Step5DeterminesShiftStepFromParallelWallDistance(int wallDistanceMm, int expectedShiftMm)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis frontWall = new(new XYZ(Mm(-100), Mm(wallDistanceMm), 0), XYZ.BasisX, Mm(20000), 0, 100);
        PlanWallAxes.Axis behind = new(new XYZ(Mm(-100), Mm(-500), 0), XYZ.BasisX, Mm(20000), 0, 101);
        DimLine[] lines =
        [
            Line(1, 0, length: 900) with { Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] },
            Line(2, 0, length: 900) with { AlongMin = Mm(1800), AlongMax = Mm(2700), Weight = BoundaryWeight.Insulation, ReferenceFaces = [new FaceKey(2, 0, 0, 0)] },
        ];
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            DimensionThresholds.PairOwnWallBestGapMm = 300;
            DimensionThresholds.PairOwnWallPenaltyGapMm = 301;
            int ownWallY = expectedShiftMm > 0 ? 300 + expectedShiftMm : 400;
            PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(ownWallY), 0), XYZ.BasisX, Mm(4000), 0, 1);
            var context = Context(new DimensionReferenceCounter(), [frontWall, behind], [ownWall]);

            DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms(lines, context));

            Assert.Equal(expectedShiftMm, Position(merged));
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Theory]
    // A 1500 mm line ahead: any shift would bring it below MergeFrontLineClearanceMm, so the clear baseline stays.
    [InlineData(1500, -1, 0)]
    [InlineData(2500, -1, 200)]
    [InlineData(1500, 1, 0)]
    public void Step5CountsOnlyLinesWithDifferingShiftNormalAsDistanceObstacles(int lineDistanceMm, int otherNormalY, int expectedShiftMm)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            DimensionThresholds.PairOwnWallBestGapMm = 300;
            DimensionThresholds.PairOwnWallPenaltyGapMm = 301;
            PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(300 + expectedShiftMm), 0), XYZ.BasisX, Mm(4000), 0, 1);
            DimLine first = Line(1, 0, length: 900) with { Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
            DimLine second = Line(2, 0, length: 900) with { AlongMin = Mm(1800), AlongMax = Mm(2700), Weight = BoundaryWeight.Insulation, ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
            PlanWallAxes.Axis thirdOwnWall = new(new XYZ(0, Mm(-5000), 0), XYZ.BasisX, Mm(4000), 0, 3);
            DimLine aheadLine = new(XYZ.BasisX, new XYZ(0, otherNormalY, 0), 0, Mm(2700), Mm(lineDistanceMm * otherNormalY), [])
            {
                TraceId = 3,
                Weight = BoundaryWeight.Brickwork,
                OwnBoundaryElementIds = [new ElementId(3)],
                ReferenceFaces = [new FaceKey(3, 0, 0, 0)],
            };
            PlanWallAxes.Axis behind = new(new XYZ(0, Mm(-900), 0), XYZ.BasisX, Mm(4000), 0, 100);
            var context = Context(new DimensionReferenceCounter(), [behind], [ownWall, thirdOwnWall]);

            List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second, aheadLine], context);

            DimLine merged = Assert.Single(result, static line => line.OwnBoundaryElementIds.Any(id => id.Value == 1));
            Assert.Equal(expectedShiftMm, Position(merged));
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Fact]
    public void Step5RevertsToPreviousAxisWhenShiftingDecreasesTotalScore()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis ownWall = new(XYZ.Zero, XYZ.BasisX, Mm(4000), 0, 1);
        DimLine first = Line(1, 0, length: 900) with { Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
        DimLine second = Line(2, 0, length: 900) with { AlongMin = Mm(1800), AlongMax = Mm(2700), Weight = BoundaryWeight.Insulation, ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
        var context = Context(new DimensionReferenceCounter(), [], [ownWall]);

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

        Assert.Equal(0, Position(merged));
    }

    [Fact]
    public void Step5StopsAfterSingleImprovingShiftEvenIfTheScoreNeverReachesTheCeiling()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(1000), 0), XYZ.BasisX, Mm(4000), 0, 1);
        DimLine first = Line(1, 0, length: 900) with { Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
        // No room: Rooms scores <= 0, so no axis reaches the early-exit ceiling and Step 5 compares totals; EndGap adds up to +1 for near ends.
        DimLine second = Line(2, 0, length: 900) with { Rooms = [], AlongMin = Mm(1800), AlongMax = Mm(2700), Weight = BoundaryWeight.Insulation, ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
        var context = Context(new DimensionReferenceCounter(), [], [ownWall]);

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

        Assert.Equal(500, Position(merged));
    }

    [Fact]
    public void MatchingNormalsAreRetainedWhenTheMergeStaysWithin300Mm()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Both parents have +Y normal. Wall in +Y is at 3000 mm, wall in -Y is at 8000 mm.
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(-8000), 0), XYZ.BasisX, Mm(4000), 0, 100),
            new(new XYZ(0, Mm(3000), 0), XYZ.BasisX, Mm(4000), 0, 101),
        ];
        DimLine first = Line(1, 0, sign: 1, length: 1000);
        DimLine second = Line(2, 0, sign: 1, length: 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter(), walls)));

        Assert.Equal(1, merged.ShiftNormal.Y, 9);
    }

    [Theory]
    [InlineData(1000, 4000, -1)]
    [InlineData(4000, 1000, 1)]
    [InlineData(3000, 3000, 1)]
    public void DifferingShiftNormalsChooseSideWithLargerParallelWallDistance(int upWallMm, int downWallMm, int expectedNormalY)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(upWallMm), 0), XYZ.BasisX, Mm(4000), 0, 100),
            new(new XYZ(0, Mm(-downWallMm), 0), XYZ.BasisX, Mm(4000), 0, 101),
        ];
        DimLine up = Line(1, 0, sign: 1, length: 1000);
        DimLine down = Line(2, 0, sign: -1, length: 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        DimLine forward = Assert.Single(RoomLineMerger.MergeAcrossRooms([up, down], Context(new DimensionReferenceCounter(), walls)));
        DimLine reverse = Assert.Single(RoomLineMerger.MergeAcrossRooms([down, up], Context(new DimensionReferenceCounter(), walls)));

        Assert.Equal(expectedNormalY, forward.ShiftNormal.Y, 9);
        Assert.Equal(expectedNormalY, reverse.ShiftNormal.Y, 9);
    }

    [Fact]
    public void Step5Below1000MmSkipsShiftAndPicksHigherExactTotalBetweenMidpointAndParent()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            // Line 1 (y=0) is bestParent (Line 2 at y=40 has dense faces).
            // Front wall at y=950 (<1000 mm ahead) forbids Step 5 shifting.
            // Case A: OwnWall at y=320 — midpoint (y=20, gap 300 mm -> +1) outscores parent (y=0, gap 320 mm -> 0.6)
            // under the steep penalty ramp, and the higher exact total keeps midpoint 20.
            DimensionThresholds.PairOwnWallBestGapMm = 300;
            DimensionThresholds.PairOwnWallPenaltyGapMm = 400;
            DimLineMeasurement.Face[] denseFaces =
            [
                .. Enumerable.Range(0, 5).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 150), 0, 0)], 100 + i, WitnessHost.Crossing)),
            ];
            PlanWallAxes.Axis frontWall = new(new XYZ(0, Mm(950), 0), XYZ.BasisX, Mm(5000), 0, 100);
            PlanWallAxes.Axis behind = new(new XYZ(0, Mm(-550), 0), XYZ.BasisX, Mm(5000), 0, 101);
            PlanWallAxes.Axis ownWallAt320 = new(new XYZ(0, Mm(320), 0), XYZ.BasisX, Mm(5000), 0, 1);
            // Different weights keep the pair Shift factor neutral; Brickwork on line 1 keeps it bestParent.
            DimLine bestParent = Line(1, 0, length: 900) with
            {
                Weight = BoundaryWeight.Brickwork,
                ElementWeights = new Dictionary<long, BoundaryWeightVote> { [1] = new(BoundaryWeight.Brickwork, "кладка") },
                ReferenceFaces = [new FaceKey(1, 0, 0, 0)],
            };
            DimLine worseParent = Line(2, 40, length: 900) with
            {
                Rooms = [],
                AlongMin = Mm(1800),
                AlongMax = Mm(2700),
                Weight = BoundaryWeight.Auxiliary,
                ElementWeights = new Dictionary<long, BoundaryWeightVote> { [2] = new(BoundaryWeight.Auxiliary, "бетон") },
                ReferenceFaces = [new FaceKey(2, 0, 0, 0)],
            };
            var references = new DimensionReferenceCounter
            {
                Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 40 ? denseFaces : [],
            };

            DimLine midWins = Assert.Single(RoomLineMerger.MergeAcrossRooms([bestParent, worseParent], Context(references, [frontWall, behind], [ownWallAt320])));
            Assert.Equal(20, Position(midWins));

            // Case B: the own wall behind the pair gives the parent the higher score (300 mm vs 320 mm at the midpoint).
            PlanWallAxes.Axis ownWallBehind = new(new XYZ(0, Mm(-300), 0), XYZ.BasisX, Mm(5000), 0, 1);
            DimLine parentWins = Assert.Single(RoomLineMerger.MergeAcrossRooms([bestParent, worseParent], Context(references, [frontWall, behind], [ownWallBehind])));
            Assert.Equal(0, Position(parentWins));
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Fact]
    public void Step5ShiftsFromStrongerBaselineAxisWhenMidpointBeatsParent()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Line 1 (y=0) is bestParent (Line 2 at y=1000 has dense faces). Midpoint is y=500.
        // OwnWall at y=1100 makes midpoint y=500 (600 mm away) beat parent y=0 (1100 mm away), both far from the ceiling.
        // Step 5 (+500 mm) must shift from stronger midpoint y=500 to y=1000, rather than from parent y=0 to y=500.
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 5).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 150), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(1100), 0), XYZ.BasisX, Mm(5000), 0, 1);
        // No room: Rooms scores <= 0, so no axis reaches the early-exit ceiling and Step 5 compares totals; EndGap adds up to +1 for near ends.
        DimLine bestParent = Line(1, 0, length: 900) with { Rooms = [], Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
        DimLine worseParent = Line(2, 1000, length: 900) with
        {
            Rooms = [],
            AlongMin = Mm(1800),
            AlongMax = Mm(2700),
            Weight = BoundaryWeight.Insulation,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [2] = new(BoundaryWeight.Insulation, "прослойка") },
            ReferenceFaces = [new FaceKey(2, 0, 0, 0)],
        };
        var context = Context(new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 1000 ? denseFaces : [],
        }, [], [ownWall]);

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([bestParent, worseParent], context));

        Assert.Equal(1000, Position(merged));
    }

    [Fact]
    public void TinyAngleBetweenParentsStillMatchesExhaustiveQueue()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double rad = 0.05 * Math.PI / 180.0;
        XYZ tiltedDir = new(Math.Cos(rad), Math.Sin(rad), 0);
        XYZ tiltedNorm = new(-Math.Sin(rad), Math.Cos(rad), 0);
        DimLine first = Line(1, 0, length: 4999.9);
        DimLine second = new(tiltedDir, tiltedNorm, Mm(4999.9), Mm(5000.6), 0, [new(new ElementId(100), 100)])
        {
            TraceId = 2,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(2)],
            ReferenceFaces = [new FaceKey(900, 0, 0, 0)],
        };
        var context = Context(new DimensionReferenceCounter());

        DimLine lazy = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        DimLine full = Assert.Single(RoomLineMerger.MergeAcrossRoomsExhaustively([first, second], context));

        Assert.Equal(full.PerpOffset, lazy.PerpOffset, 9);
        Assert.Equal(full.Length, lazy.Length, 9);
    }

    [Theory]
    [InlineData(2000, -5000, -1, -400)]
    [InlineData(5000, -2000, 1, 500)]
    public void DifferingShiftNormalsAndGapStepFollowTheLargerFrontGap(int upWallMm, int downWallMm, int expectedNormalY, int expectedWorldYMm)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(upWallMm), 0), XYZ.BasisX, Mm(8000), 0, 100),
            new(new XYZ(0, Mm(downWallMm), 0), XYZ.BasisX, Mm(8000), 0, 101),
        ];
        // The midpoint line gate stays below the ceiling, so the ladder explores: the gap step moves the merge
        // toward the larger front gap (from the best of the midpoint and both parent axes), and the result normal follows the same wall-driven side.
        DimLine first = Line(1, 0, sign: 1, length: 4000);
        DimLine second = Line(2, -200, sign: -1, length: 4000) with { AlongMin = Mm(2000), AlongMax = Mm(6000) };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter(), walls)));

        Assert.Equal(expectedNormalY, merged.ShiftNormal.Y, 9);
        Assert.Equal(expectedWorldYMm, UnitManager.FootToWholeMm(merged.PerpOffset * merged.ShiftNormal.Y));
    }

    [Fact]
    public void Step5UsesGapProbesAndIncludesGapObstacles()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            DimensionThresholds.PairOwnWallBestGapMm = 300;
            DimensionThresholds.PairOwnWallPenaltyGapMm = 301;
            // Merged span is 0..2700 mm (probes at 450, 1350, 2250).
            // Back parallel wall at y=4000 + short column obstacle at y=1000 over 1200..1500 (hits 1 probe) -> Gap = (4000 + 1000 + 4000)/3 = 3000 mm -> step 300.
            PlanWallAxes.Axis frontWall = new(new XYZ(0, Mm(4000), 0), XYZ.BasisX, Mm(4000), 0, 100);
            PlanWallAxes.Axis behind = new(new XYZ(0, Mm(-900), 0), XYZ.BasisX, Mm(4000), 0, 102);
            PlanWallAxes.Axis columnEdge = new(new XYZ(Mm(1200), Mm(1000), 0), XYZ.BasisX, Mm(300), 0, 101);
            PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(600), 0), XYZ.BasisX, Mm(4000), 0, 1);
            DimLine first = Line(1, 0, length: 900) with { Weight = BoundaryWeight.Brickwork, ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
            DimLine second = Line(2, 0, length: 900) with { AlongMin = Mm(1800), AlongMax = Mm(2700), Weight = BoundaryWeight.Insulation, ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
            var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [ownWall], [frontWall, behind], new TraceIds())
            {
                GapObstacles = [frontWall, behind, columnEdge],
            };

            DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

            Assert.Equal(300, Position(merged));
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Fact]
    public void WallRejectedMidpointAndParentFallBackWithoutStep5()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis nearWall = new(XYZ.Zero, XYZ.BasisX, Mm(5000), 0, 100);
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 5).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 150), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 200 ? denseFaces : [],
        };

        // Line 1 (y=0, bestParent) and Line 2 (y=200): mid=100 and parent=0 both violate Line 2's 200 mm gap (< 200 -> near-wall),
        // so both of them are rejected; the other parent's axis (y=200, Line 2's own) has no new gap violation and wins (no wall shift, no Step 5).
        DimLine shifted = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 900), Line(2, 200, length: 900) with { AlongMin = Mm(1000), AlongMax = Mm(1900) }],
            Context(references, [nearWall])));
        Assert.Equal(200, Position(shifted));

        // With a unified 300 mm threshold, Line 3 (y=400, bestParent) passes directly even though Line 4 (y=-100) crosses wall y=0.
        DimLine bandMerged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(3, 400, length: 2000), Line(4, -100, length: 900) with { AlongMin = Mm(2000), AlongMax = Mm(2900) }],
            Context(new DimensionReferenceCounter(), [nearWall])));
        Assert.Equal(400, Position(bandMerged));

        // Opposing lines at y=-50 (bestParent) and y=400 (in old 300..500 band) across wall y=0:
        // mid=175 and parent=-50 both fail < 300, so the other parent's axis (y=-400, 400 mm from wall y=0) wins; no wall fallback needed.
        var opposingRefs = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == -400 ? denseFaces : [],
        };
        DimLine fallbackMerged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(5, -50, length: 2000), Line(6, -400, sign: -1, length: 900) with { AlongMin = Mm(2000), AlongMax = Mm(2900) }],
            Context(opposingRefs, [nearWall])));
        Assert.Equal(400, Math.Abs(Position(fallbackMerged)));
    }

    [Fact]
    public void Step5RevertsWhenShiftedScoreEqualsBaseline()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Lines at y=5000 (far from wall, Gap=+1, OwnWall=0, Proportion=0): shifting +500 to y=5500 gives identical Total -> stays at baseline 5000.
        DimLine first = Line(1, 5000, length: 900);
        DimLine second = Line(2, 5000, length: 900) with { AlongMin = Mm(1800), AlongMax = Mm(2700) };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter())));

        Assert.Equal(5000, Position(merged));
    }

    [Fact]
    public void MultiLineWithWallsAndOpposingNormalsMatchesExhaustiveQueue()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(-3500), 0), XYZ.BasisX, Mm(15000), 0, 100),
            new(new XYZ(0, Mm(4500), 0), XYZ.BasisX, Mm(15000), 0, 101),
            new(new XYZ(Mm(3000), Mm(1200), 0), XYZ.BasisY, Mm(2000), Mm(200), 102),
        ];
        DimLine[] lines =
        [
            Line(1, 0, sign: 1, length: 900),
            Line(2, -400, sign: -1, length: 900) with { AlongMin = Mm(1000), AlongMax = Mm(1900) },
            Line(3, 600, sign: 1, length: 900) with { AlongMin = Mm(2500), AlongMax = Mm(3400) },
            Line(4, -1200, sign: -1, length: 1200) with { AlongMin = Mm(3600), AlongMax = Mm(4800) },
        ];
        var context = Context(new DimensionReferenceCounter(), walls);

        List<DimLine> lazy = [.. RoomLineMerger.MergeAcrossRooms(lines, context).OrderBy(static l => l.TraceId)];
        List<DimLine> full = [.. RoomLineMerger.MergeAcrossRoomsExhaustively(lines, context).OrderBy(static l => l.TraceId)];

        Assert.Equal(full.Count, lazy.Count);
        for (int i = 0; i < lazy.Count; i++)
        {
            Assert.Equal(full[i].PerpOffset, lazy[i].PerpOffset, 9);
            Assert.Equal(full[i].ShiftNormal.Y, lazy[i].ShiftNormal.Y, 9);
            Assert.Equal(full[i].AlongMin, lazy[i].AlongMin, 9);
            Assert.Equal(full[i].AlongMax, lazy[i].AlongMax, 9);
        }
    }
}

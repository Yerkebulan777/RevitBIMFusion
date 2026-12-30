using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisWallTests
{
    [Fact]
    public void PlacementKeepsGeometricDuplicatesCollapsedAfterMerge()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0, sign: -1));
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(Mm(400), Mm(300), 0), XYZ.BasisY, Mm(400), Mm(50), 1),
            new(new XYZ(Mm(410), Mm(-900), 0), XYZ.BasisY, Mm(600), Mm(50), 2),
        ];
        var axis = pair.CreateSpanAtOffset(0);
        Assert.Null(RoomMergePair.GetAxisRejectionReason(pair, axis, [], walls.ToLookup(w => w.HostId)));
        DimLine line = RoomMergePair.BuildMergedLine(pair, axis);
        Assert.Null(RoomMergePair.GetPlacementWallRejection(line with { PerpOffset = Mm(100) }, walls));
    }

    [Theory]
    [InlineData(2376, false, 1, "behind-parent 1575>1500")]
    [InlineData(2376, true, 1, "behind-parent 1575>1500")]
    [InlineData(2451, false, 1, null)]
    [InlineData(2376, false, -1, null)]
    public void AxisFarBehindBothSameShiftParentsIsRejected(double axisMm, bool reversed, int secondSign, string? expected)
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 3951), Line(2, 3951, sign: secondSign));
        var axis = pair.CreateSpanAtOffset(Mm(axisMm));
        Assert.Equal(expected, RoomMergePair.GetAxisRejectionReason(pair, reversed ? axis.Reversed : axis, [], null));
    }

    [Fact]
    public void LaterMergeRechecksEarlierOpposingParentsOnNewAxis()
    {
        MergeFrame parents = MergeFrame.Create(Line(1, 0), Line(2, 0, sign: -1));
        DimLine merged = RoomMergePair.BuildMergedLine(parents, parents.CreateSpanAtOffset(0));
        MergeFrame next = MergeFrame.Create(merged, Line(3, 250));
        var own = new PlanWallAxes.Axis[]
        {
            new(new XYZ(Mm(400), Mm(-300), 0), XYZ.BasisY, Mm(400), Mm(50), 1),
            new(new XYZ(Mm(600), Mm(400), 0), XYZ.BasisY, Mm(600), Mm(50), 2),
        }.ToLookup(w => w.HostId);
        DimLine measured = RoomMergePair.BuildMergedLine(next, next.CreateSpanAtOffset(0)) with
        {
            ReferenceAlongFt = [Mm(450), Mm(550)],
            ReferenceOwners = [new(1, BoundaryWeight.Brickwork), new(2, BoundaryWeight.Brickwork)],
        };
        Assert.Null(RoomMergePair.GetMeasuredSegmentRejection(measured, own));
        Assert.StartsWith("side-segment", RoomMergePair.GetMeasuredSegmentRejection(measured with { PerpOffset = Mm(250) }, own));
    }

    [Fact]
    public void MergeChecksWitnessDistanceBeforeAdoption()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0) with { DimensionElementIds = [99] }, Line(2, 50));
        var own = new PlanWallAxes.Axis[] { new(new XYZ(0, Mm(1501), 0), XYZ.BasisX, Mm(2000), 0, 99) }
            .ToLookup(wall => wall.HostId);
        var axis = pair.CreateSpanAtOffset(0);
        Assert.False(RoomMergePair.FindWallRange(pair, own)!.Value.Contains(0));
        Assert.StartsWith("wall-axis", RoomMergePair.GetAxisRejectionReason(pair, axis, [], own));
        Assert.Null(RoomMergePair.GetAxisRejectionReason(pair, pair.CreateSpanAtOffset(Mm(1)), [], own));
        DimLine merged = RoomMergePair.BuildMergedLine(pair, axis);
        Assert.Contains(99L, merged.BoundaryRawIds);
        MergeFrame next = MergeFrame.Create(merged, Line(3, 50));
        Assert.StartsWith("wall-axis", RoomMergePair.GetAxisRejectionReason(next, axis, [], own));
    }

    [Theory]
    [InlineData(2000, 4000, 0, -1)]
    [InlineData(2000, 4000, 500, -1)]
    [InlineData(2000, 4000, 1000, -1)]
    [InlineData(4000, 2000, 0, 1)]
    [InlineData(0, 2000, 500, 1)]
    [InlineData(2000, 0, 500, -1)]
    [InlineData(0, 0, 500, 1)]
    [InlineData(2000, 2000, 500, 1)]
    [InlineData(1000, 2000, 500, -1)]
    [InlineData(1000, 0, 500, -1)]
    [InlineData(1000, 500, 500, 1)]
    public void OpposingNormalsOnShortParentAxesUseFreeSpace(int front, int back, int target, int expectedSign)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        List<PlanWallAxes.Axis> walls = [];
        if (front > 0)
        {
            walls.Add(Wall(target + front, 100));
        }
        if (back > 0)
        {
            walls.Add(Wall(target - back, 101));
        }

        DimLine first = Line(1, target, length: 1000);
        DimLine second = Line(2, -target, -1, length: 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds()) { BuildingCenter = new XYZ(0, Mm(10000), 0) }));
        Assert.Equal(expectedSign, merged.ShiftNormal.Y, 9);
    }

    [Theory]
    [InlineData(-1000, 500)] // A column 1500 mm from the midpoint axis does not matter.
    [InlineData(200, 500)] // Exactly 300 mm from the midpoint axis is allowed.
    [InlineData(201, 1000)] // 299 mm: the midpoint axis is rejected, the parent axis 1000 mm (500 mm from the column) takes the merge.
    [InlineData(500, 1000)] // The column centre on the midpoint axis.
    public void ColumnCentreKeepsMergedAxisAtLeast300MmAway(int columnYMm, int expectedMm)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds())
        {
            ColumnCenters = [new ColumnCenter(7, new XYZ(Mm(1000), Mm(columnYMm), 0))],
        };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

        Assert.Equal(expectedMm, Position(merged));
    }

    // Column centre at 1000 mm, both parents 1000 mm from it. Shift normal +Y: the centre is ahead of an axis below it (500 mm) and behind an axis above it (250 mm).
    [Theory]
    [InlineData(501, 1, true)]
    [InlineData(500, 1, false)]
    [InlineData(1249, 1, true)]
    [InlineData(1250, 1, false)]
    [InlineData(1250, -1, true)] // The merged line shifts the other way: the centre is ahead, 250 < 500.
    public void ColumnCentreAheadKeepsFiveHundredAndBehindKeepsTwoHundredFifty(int axisPerpMm, int normalSign, bool rejected)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0) with { AlongMin = Mm(900), AlongMax = Mm(1800) });
        IReadOnlyList<ColumnCenter> columns = [new ColumnCenter(7, new XYZ(Mm(900), Mm(1000), 0))];

        string? reason = RoomMergePair.GetColumnRejectionReason(pair, pair.CreateSpanAtOffset(Mm(axisPerpMm)), columns, normalSign);

        Assert.Equal(rejected, reason is not null);
    }

    // Revit puts dimension text left of vertical lines (-X) and above horizontal lines (+Y), so a column on the text side keeps 500 mm even behind the shift normal.
    [Theory]
    [InlineData(0, 1, 1, 0, 1000, 1499, 1, true)]    // V, n=+X, column left (text side, behind): 499 < 500
    [InlineData(0, 1, 1, 0, 1000, 1500, 1, false)]   // V, n=+X, column left (text side, behind): 500 passes
    [InlineData(0, 1, -1, 0, 1000, -1499, -1, true)] // V, frame n=-X, effective n=+X (normalSign=-1): 499 < 500
    [InlineData(0, 1, -1, 0, 1000, -1500, -1, false)]
    [InlineData(0, 1, -1, 0, 1000, -751, 1, true)]   // V, n=-X, column right (non-text side, behind): 249 < 250
    [InlineData(0, 1, -1, 0, 1000, -750, 1, false)]  // V, n=-X, column right (non-text side, behind): 250 passes
    [InlineData(1, 0, 0, -1, 1000, -501, 1, true)]   // H, n=-Y, column above (text side, behind): 499 < 500
    [InlineData(1, 0, 0, -1, 1000, -500, 1, false)]  // H, n=-Y, column above (text side, behind): 500 passes
    public void ColumnCentreOnTextSideKeepsFiveHundredEvenBehindShiftNormal(
        int dirX, int dirY, int normX, int normY, int columnWorldMm, int axisPerpMm, int normalSign, bool rejected)
        => Assert.Equal(rejected, ColumnRejected(dirX, dirY, normX, normY, columnWorldMm, axisPerpMm, normalSign, 0, 0));

    // 300x750 column (HalfX=150, HalfY=375): clearance is measured from the column face along the shift normal.
    [Theory]
    [InlineData(0, 1, 1, 0, 1000, 1649, 1, true)]  // V, n=+X, column left (face at 1150): 499 < 500
    [InlineData(0, 1, 1, 0, 1000, 1650, 1, false)] // V, n=+X, column left (face at 1150): 500 passes
    [InlineData(1, 0, 0, -1, 1000, -126, 1, true)] // H, n=-Y, column above (bottom face at 625): 499 < 500
    [InlineData(1, 0, 0, -1, 1000, -125, 1, false)] // H, n=-Y, column above (bottom face at 625): 500 passes
    public void ColumnFaceClearanceSubtractsColumnHalfExtent(
        int dirX, int dirY, int normX, int normY, int columnWorldMm, int axisPerpMm, int normalSign, bool rejected)
        => Assert.Equal(rejected, ColumnRejected(dirX, dirY, normX, normY, columnWorldMm, axisPerpMm, normalSign, 150, 375));

    private static bool ColumnRejected(
        int dirX, int dirY, int normX, int normY, int columnWorldMm, int axisPerpMm, int normalSign, double halfXMm, double halfYMm)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        var frameLine = new DimLine(
            new XYZ(dirX, dirY, 0),
            new XYZ(normX, normY, 0),
            0,
            Mm(1800),
            0,
            [new(new ElementId(100), 100)])
        {
            TraceId = 1,
            Weight = BoundaryWeight.Brickwork,
        };
        MergeFrame pair = MergeFrame.Create(frameLine, frameLine with { AlongMin = Mm(900), AlongMax = Mm(1800) });
        var columnPoint = new XYZ(
            dirX == 0 ? Mm(columnWorldMm) : Mm(900),
            dirY == 0 ? Mm(columnWorldMm) : Mm(900),
            0);
        IReadOnlyList<ColumnCenter> columns = [new ColumnCenter(7, columnPoint, Mm(halfXMm), Mm(halfYMm))];

        return RoomMergePair.GetColumnRejectionReason(pair, pair.CreateSpanAtOffset(Mm(axisPerpMm)), columns, normalSign) is not null;
    }

    [Theory]
    [InlineData(1, 650)]  // Vertical, n=+X: wall (HalfWidth 150) is on the text side (left), so past its face the axis keeps 500 mm: 150 + 500
    [InlineData(-1, -650)] // Shifting to the left side of the wall: it is ahead along the shift normal, 500 mm past the face
    public void TryShiftAwayFromWallKeepsFiveHundredPastFaceOnTextSide(int shiftSide, int expectedMm)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        PlanWallAxes.Axis[] walls = [new(new XYZ(0, 0, 0), XYZ.BasisY, Mm(3000), Mm(150), 8)];
        MergeFrame pair = MergeFrame.Create(VerticalLine(1, 200), VerticalLine(2, 300));
        var result = RoomMergePair.TryShiftAwayFromWall(
            pair,
            new(walls[0], Mm(50), 500),
            walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId),
            shiftSide: shiftSide);
        Assert.NotNull(result.Axis);
        Assert.Equal(expectedMm, UnitManager.FootToWholeMm(result.Axis!.Value.PerpOffset));
    }

    [Fact]
    public void ShiftIsRejectedWhenAnotherThickWallIsWithinFaceClearance()
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, 0, 0), XYZ.BasisY, Mm(3000), Mm(150), 8),
            new(new XYZ(Mm(900), 0, 0), XYZ.BasisY, Mm(3000), Mm(100), 9),
        ];
        MergeFrame pair = MergeFrame.Create(VerticalLine(1, 200), VerticalLine(2, 300));
        var result = RoomMergePair.TryShiftAwayFromWall(
            pair,
            new(walls[0], Mm(50), 500),
            walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId),
            shiftSide: 1);
        Assert.Null(result.Axis);
        Assert.Equal("near-wall 9 150<500", result.Why);
    }

    // Column centre at x=-1000, HalfX=150 (face at -850), shift normal +X. A parent already close to the face may stay there but not go closer;
    // a parent inside the column (face gap 0) must not zero the limit.
    [Theory]
    [InlineData(-700, -700, false)] // parent at 150 mm from the face keeps its gap
    [InlineData(-700, -701, true)]  // closer than the parent: 149 mm
    [InlineData(-700, -699, false)] // further than the parent
    [InlineData(-900, -700, true)]  // parent inside the column: full 500 mm limit applies
    [InlineData(-900, -350, false)] // 500 mm from the face passes
    public void ColumnFaceKeepsParentGapButInsideParentDoesNotZeroLimit(int parentPerpMm, int axisPerpMm, bool rejected)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        DimLine parent = VerticalLine(1, parentPerpMm);
        MergeFrame pair = MergeFrame.Create(parent, parent with { AlongMin = Mm(900), AlongMax = Mm(1800) });
        IReadOnlyList<ColumnCenter> columns = [new ColumnCenter(7, new XYZ(Mm(-1000), Mm(900), 0), Mm(150), Mm(375))];

        string? reason = RoomMergePair.GetColumnRejectionReason(pair, pair.CreateSpanAtOffset(Mm(axisPerpMm)), columns);

        Assert.Equal(rejected, reason is not null);
    }

    private static DimLine VerticalLine(int id, double offsetMm)
        => new(XYZ.BasisY, new XYZ(1, 0, 0), 0, Mm(1800), Mm(offsetMm), [new(new ElementId(100), 100)])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
        };

    [Theory]
    [InlineData(-1500, 1)] // The parent axis at 0 is still within the own-wall maximum, so the pair merges.
    [InlineData(-1501, 2)] // Every axis (0, midpoint, 1000) is beyond it.
    public void RejectsAxisBeyondOwnWallMaximum(int ownWall, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 0 ? denseFaces : [],
        };
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], Context(references, own: [Wall(ownWall, 1)]));
        Assert.Equal(expectedCount, result.Count);
        if (expectedCount == 1)
        {
            Assert.Equal(0, Position(result[0]));
        }
    }

    [Theory]
    [InlineData(-1500, 1)] // The parent axis at 0 is still within the own-wall maximum, so the pair merges.
    [InlineData(-1501, 2)] // Every axis (0, midpoint, 1000) is beyond it.
    public void OpposingNormalsUseUniformOwnWallMaximum(int ownWall, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y) == 0 ? denseFaces : DimensionReferenceCounter.MergedEndFaces(line),
        };
        DimLine first = Line(1, 0);
        DimLine second = Line(2, -1000, -1) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        var context = new DimLineContext(new View(), references, [Wall(ownWall, 1)], [], new TraceIds()) { BuildingCenter = new XYZ(0, Mm(10000), 0) };
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], context);
        Assert.Equal(expectedCount, result.Count);
        if (expectedCount == 1)
        {
            double y = UnitManager.FootToWholeMm(result[0].PerpOffset * result[0].ShiftNormal.Y);
            Assert.Equal(-300, y);
            Assert.InRange(Math.Abs(y - ownWall), 0, 1500);
        }
    }

    [Fact]
    public void ParentAxisUsesItsOwnNormalWhenMidpointIsRejected()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLine first = Line(1, 0);
        DimLine second = Line(2, -1000, -1) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };
        DimLineContext context = Context(new DimensionReferenceCounter(), [Wall(-3000, 10), Wall(3500, 11)], [Wall(-1500, 1)]);
        MergeFrame frame = MergeFrame.Create(first, second);
        Assert.True(RoomMergePair.ChoosePlanMergeAxis(frame, frame.CreateSpanAtOffset(frame.MidPerpOffset), context.GapObstacles, []).ShiftNormal.Y < 0);

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

        Assert.Equal(0, UnitManager.FootToWholeMm(merged.CenterPoint.Y));
        Assert.Equal(1, merged.ShiftNormal.Y);
    }

    [Theory]
    [InlineData(100, 1000, 1)]
    [InlineData(150, 1649, -1)]
    [InlineData(150, 1650, 1)]
    [InlineData(150, 1651, 1)]
    public void MatchingParentNormalsCheckForwardGapAfterAnyAxisShift(int offsetMm, int wallMm, int expectedNormalY)
    {
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 100);
        DimLineContext context = Context(new DimensionReferenceCounter(), [Wall(-4500, 10), Wall(wallMm, 11)]);
        MergeFrame pair = MergeFrame.Create(first, second);

        var axis = RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(Mm(offsetMm)), context.GapObstacles, []);
        Assert.Equal(expectedNormalY, axis.ShiftNormal.Y);
        Assert.Equal(offsetMm, UnitManager.FootToWholeMm(RoomLineCornerJoin.GetPointAt(axis, axis.AlongMin).Y));
    }

    [Theory]
    [InlineData(1499, -1)]
    [InlineData(1500, 1)]
    [InlineData(1501, 1)]
    public void ExistingAxisFrom1500MmKeepsItsNormalOverTheFreerSide(int lengthMm, int expectedNormalY)
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0, length: lengthMm), Line(2, -100, -1));
        DimLineContext context = Context(new DimensionReferenceCounter(), [Wall(-4500, 10), Wall(1000, 11)]);

        Assert.Equal(expectedNormalY, RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, []).ShiftNormal.Y);
    }

    [Theory]
    [InlineData(1499, -1)]
    [InlineData(1500, 1)]
    public void LongAxisNormalTakesPriorityEvenAfterMovingMoreThan300Mm(int lengthMm, int expectedNormalY)
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0, length: lengthMm), Line(2, -350));
        DimLineContext context = Context(new DimensionReferenceCounter(), [Wall(-4500, 10), Wall(1000, 11)]);

        var axis = RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, [], startOffset: Mm(-350));
        Assert.Equal(expectedNormalY, axis.ShiftNormal.Y);
    }

    [Fact]
    public void ColumnClearanceRejectsTheAxisWithoutChangingTheTextNormal()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 100), Line(2, -200, -1));
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Wall(-4500, 10), Wall(1000, 11)], new TraceIds())
        {
            ColumnCenters = [new ColumnCenter(100, new XYZ(Mm(500), Mm(-350), 0))],
        };
        Assert.Equal(-1, RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, []).ShiftNormal.Y);

        var (axis, offset, rejection) = RoomMergePair.EvaluatePlanMergeAxis(pair, 0, context, [], reverse: true);

        Assert.StartsWith("near-column 100", rejection);
        Assert.Equal(0, offset);
        Assert.Equal(-1, axis.ShiftNormal.Y);
    }

    [Fact]
    public void SubMillimetreGapDifferenceBeyondRectangleDepthStillDecidesTheSide()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0, -1));
        DimLineContext context = Context(new DimensionReferenceCounter(), [Wall(-6000.4, 10), Wall(6000, 11)]);

        Assert.Equal(-1, RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, []).ShiftNormal.Y);
    }

    [Fact]
    public void NeighbourCrowdingDecidesTheSideWhenWallGapsAreEqual()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0, -1));
        DimLineContext context = Context(new DimensionReferenceCounter());

        Assert.Equal(-1, RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, [Line(3, 600)]).ShiftNormal.Y);
    }

    [Theory]
    [InlineData(100, -1)]
    [InlineData(50, 1)]
    public void EqualSpacePrefersTheNearestParentAndThenTheLongest(double offsetMm, int expectedNormal)
    {
        DimLine longer = Line(1, 0, length: 4000);
        DimLine shorter = Line(2, -100, -1);
        MergeFrame pair = MergeFrame.Create(longer, shorter);
        DimLineContext context = Context(new DimensionReferenceCounter());

        Assert.Equal(expectedNormal, RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(Mm(offsetMm)), context.GapObstacles, []).ShiftNormal.Y);
    }

    [Fact]
    public void OpposingParentNormalsWithEqualSpaceAreIndependentOfParentOrder()
    {
        DimLine first = Line(1, 0, -1);
        DimLine second = Line(2, 0);
        DimLineContext context = Context(new DimensionReferenceCounter());

        foreach (MergeFrame pair in new[] { MergeFrame.Create(first, second), MergeFrame.Create(second, first) })
        {
            var axis = RoomMergePair.ChoosePlanMergeAxis(pair, pair.CreateSpanAtOffset(0), context.GapObstacles, []);
            Assert.Equal(1, axis.ShiftNormal.Y);
        }
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(50, 2)]
    [InlineData(51, 2)]
    public void OwnWallRuleAppliesAtAnyPerpGap(int gap, int count)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, gap)], Context(new DimensionReferenceCounter(), own: [Wall(-10000, 1)])).Count);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    public void AxisInsideOwnWallRangeStillChecksOppositeSideSegment(int sign, bool rejected)
    {
        // Frame wall faces 350/450 ahead of the axis, item wall faces 550/650 behind it: a 100 mm segment across the axis.
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 600 * sign, sign));
        var own = new PlanWallAxes.Axis[]
        {
            new(new XYZ(Mm(400), Mm(100), 0), XYZ.BasisY, Mm(1000), Mm(50), 1),
            new(new XYZ(Mm(600), Mm(-1100), 0), XYZ.BasisY, Mm(1000), Mm(50), 2),
        }.ToLookup(static wall => wall.HostId);
        RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(Mm(50));
        RoomMergePair.WallRange range = RoomMergePair.FindWallRange(pair, own)!.Value;

        Assert.True(range.Contains(axis.PerpOffset));
        Assert.Null(RoomMergePair.GetAxisRejectionReason(pair, axis, [], own, range: range));
        DimLine measured = RoomMergePair.BuildMergedLine(pair, axis) with
        {
            ReferenceAlongFt = [Mm(450), Mm(550)],
            ReferenceOwners = [new(1, BoundaryWeight.Brickwork), new(2, BoundaryWeight.Brickwork)],
        };
        string? miss = RoomMergePair.GetMeasuredSegmentRejection(measured, own);
        if (rejected)
        {
            Assert.StartsWith("side-segment", miss);
        }
        else
        {
            Assert.Null(miss);
        }
    }

    [Theory]
    [InlineData(1000, 499, true)]
    [InlineData(200, 500, false)]
    public void OnlyRetainedNeighboursDetermineSegment(double wallSpacing, double actualGap, bool rejected)
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0, -1));
        var own = new PlanWallAxes.Axis[]
        {
            new(new XYZ(0, Mm(100), 0), XYZ.BasisY, Mm(500), Mm(50), 1),
            new(new XYZ(Mm(wallSpacing), Mm(-600), 0), XYZ.BasisY, Mm(500), Mm(50), 2),
        }.ToLookup(w => w.HostId);
        DimLine measured = RoomMergePair.BuildMergedLine(pair, pair.Frame.Span) with
        {
            ReferenceAlongFt = [0, Mm(actualGap)],
            ReferenceOwners = [new(1, BoundaryWeight.Brickwork), new(2, BoundaryWeight.Brickwork)],
        };
        Assert.Equal(rejected, RoomMergePair.GetMeasuredSegmentRejection(measured, own) is not null);
        Assert.Null(RoomMergePair.GetMeasuredSegmentRejection(measured with
        {
            ReferenceAlongFt = [0, Mm(250), Mm(actualGap)],
            ReferenceOwners = [measured.ReferenceOwners[0], new(3, BoundaryWeight.Invisible), measured.ReferenceOwners[1]],
        }, own));
    }

    [Fact]
    public void SharedMergeChecksOwnWallsAtAnyPerpGap()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 50));
        var own = new[] { Wall(-10000, 1) }.ToLookup(static wall => wall.HostId);

        Assert.NotNull(RoomMergePair.GetAxisRejectionReason(pair, pair.Frame.Span, [], own));
    }

    [Fact]
    public void FiftyMillimetrePairCanMergeWithWallBetweenPenalty()
    {
        using var pairMin = new PairMinScoreScope();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 2000), Line(2, 40, length: 2000)],
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) }, [Wall(20, 100)])));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(600, 1)]
    [InlineData(599, 2)]
    public void ShiftAfterThreeWallFailuresIsRechecked(int otherWall, int count)
    {
        using var scope = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls = otherWall == 0 ? [Wall(0, 100)] : [Wall(0, 100), Wall(otherWall, 101)];
        MergeFrame pair = MergeFrame.Create(Line(1, 160), Line(2, 260));
        var result = RoomMergePair.TryShiftAwayFromWall(pair, new(walls[0], Mm(160), 300), walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId), shiftSide: 1);
        Assert.Equal(count == 1, result.Axis is not null);
        if (count == 1)
        {
            Assert.Equal(300, UnitManager.FootToWholeMm(result.Axis!.Value.PerpOffset));
        }
    }

    [Theory]
    [InlineData(1, 400)]   // Wall at y=0 (HalfWidth=150): axis shifts behind +Y (non-text side) to 150 + 250 = 400
    [InlineData(-1, -650)] // Wall at y=0 (HalfWidth=150): axis shifts ahead of +Y (against normal) to -150 - 500 = -650
    public void TryShiftAwayFromWallOffsetsPastWallHalfWidth(int shiftSide, int expectedMm)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        PlanWallAxes.Axis[] walls = [Wall(0, 100) with { HalfWidth = Mm(150) }];
        MergeFrame pair = MergeFrame.Create(Line(1, 200), Line(2, 300));
        var result = RoomMergePair.TryShiftAwayFromWall(
            pair,
            new(walls[0], Mm(50), 250),
            walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId),
            shiftSide: shiftSide);
        Assert.NotNull(result.Axis);
        Assert.Equal(expectedMm, UnitManager.FootToWholeMm(result.Axis!.Value.PerpOffset));
    }

    [Theory]
    [InlineData(150, true)]
    [InlineData(-250, false)] // both parents (150, 250) are inside the 300 mm limit: a crossing axis keeps the floor (here the limit), not the farther parent's 250
    [InlineData(-299, false)]
    [InlineData(-300, true)]
    public void CloserPriorSameSideGapRequiresFloorOnWallCrossing(int targetMm, bool allowed)
    {
        using var scope = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls = [Wall(0, 100)];
        MergeFrame pair = MergeFrame.Create(Line(1, 150), Line(2, 250) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });
        string? reason = RoomMergePair.GetAxisRejectionReason(pair, pair.CreateSpanAtOffset(Mm(targetMm)), walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId));
        Assert.Equal(allowed, reason is null);
    }

    [Theory]
    [InlineData(160, 160, 160)]
    [InlineData(160, 260, 210)]
    [InlineData(260, 260, 260)]
    public void EachOrdinaryAxisBelowFloorIsAvailableWhenPriorGapIsPreserved(int firstY, int secondY, int expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(1, firstY), Line(2, secondY) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }],
            Context(new DimensionReferenceCounter(), [Wall(0, 100), Wall(600, 101)])));
        Assert.Equal(expected, Position(merged));
    }

    // A wall at 0 between parents 100 and 150 mm from it: both are inside the 500 mm limit and closer than the 300 mm floor,
    // so the axis moves to 300 mm past the face on the farther parent's side (-150 -> -300); another wall closer than 300 mm there stops the shift.
    [Theory]
    [InlineData(null, -300)]
    [InlineData(-450, null)]
    public void NearParentsAcrossWallShiftToFloorUnlessAnotherWallIsCloser(int? otherWallMm, int? expectedMm)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        PlanWallAxes.Axis[] walls = otherWallMm is int other ? [Wall(0, 100), Wall(other, 101)] : [Wall(0, 100)];
        MergeFrame pair = MergeFrame.Create(Line(1, 100), Line(2, -150) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });

        var result = RoomMergePair.FindWallFloorOffset(pair, walls);

        Assert.True(result.Applies);
        Assert.Equal(expectedMm, result.Perp is double perp ? (int)UnitManager.FootToWholeMm(perp) : null);
    }

    [Fact]
    public void FloorShiftDoesNotApplyWhenFartherParentKeepsTheFloor()
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        MergeFrame pair = MergeFrame.Create(Line(1, 100), Line(2, -350) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });

        Assert.False(RoomMergePair.FindWallFloorOffset(pair, [Wall(0, 100)]).Applies);
    }

    [Fact]
    public void StageElevenMergesNearParentsAcrossWallAtFloor()
    {
        using var scope = new PairMinScoreScope(lineMin: -100, pairMin: -100, wallAhead: 500, wallBehind: 250);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(1, 100), Line(2, -150) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }],
            Context(new DimensionReferenceCounter(), [Wall(0, 100)])));
        Assert.Equal(300, Math.Abs(Position(merged)));
    }

    // Parents that point toward or away from each other can reverse the merged line's direction, which flips which side of the wall is "ahead";
    // the floor candidate must pass the real wall check either way.
    [Theory]
    [InlineData(1, -1)]
    [InlineData(-1, 1)]
    public void StageElevenMergesNearOpposingParentsAcrossWallAtFloor(int firstSign, int secondSign)
    {
        using var scope = new PairMinScoreScope(lineMin: -100, pairMin: -100, wallAhead: 500, wallBehind: 250);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            // The offset is measured along each line's own normal: the lines stand at y = 100 and y = -150 on both sides of the wall at y = 0.
            [Line(1, 100 * firstSign, firstSign), Line(2, -150 * secondSign, secondSign) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }],
            Context(new DimensionReferenceCounter(), [Wall(0, 100)])));
        Assert.Equal(300, Math.Abs(Position(merged)));
    }

    // The front floor protects only a line ahead that faces the opposite way, is at least 1500 mm long and overlaps the axis by more than half of its length.
    [Theory]
    [InlineData(2000, 0, -1, 250)]
    [InlineData(2000, 400, -1, 250)]
    [InlineData(1400, 0, -1, null)]
    [InlineData(2000, 600, -1, null)]
    [InlineData(2000, 450, -1, null)]
    [InlineData(2000, 0, 1, null)]
    public void FrontFloorGapProtectsOnlyLongOpposingLinesOverlappingMoreThanHalf(int length, int alongMm, int sign, int? expectedMm)
    {
        DimLine axis = Line(1, 0);
        // The offset runs along the line's own normal: with sign -1 the line stands at y = +250, ahead of the axis; with sign 1 it faces the same way.
        DimLine ahead = Line(9, 250 * sign, sign, length) with { AlongMin = Mm(alongMm), AlongMax = Mm(alongMm + length) };

        double? gap = RoomMergePair.FindFrontFloorGap(axis.Span, ahead);

        Assert.Equal(expectedMm, gap is double ft ? (int)UnitManager.FootToWholeMm(ft) : null);
    }

    // 299.999 mm is the floor up to rounding (an axis moved to the floor is re-measured on the next pass): it must not be flagged again.
    [Theory]
    [InlineData(-300)]
    [InlineData(-299.999)]
    public void FrontFloorGapIgnoresLineThatAlreadyKeepsTheFloor(double offsetMm)
    {
        DimLine ahead = Line(9, offsetMm, -1, 2000);

        Assert.Null(RoomMergePair.FindFrontFloorGap(Line(1, 0).Span, ahead));
    }

    // The offset of a line pointing down (-Y) is measured along -Y; the moved axis keeps that direction and reports its offset along the frame's own normal (+Y).
    [Fact]
    public void ShiftBackFromFrontLineKeepsReversedDirectionAndReportsFramePerp()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 100));
        RoomLineCornerJoin.AxisSpan reversed = pair.CreateSpanAtOffset(Mm(50)).Reversed;

        (RoomLineCornerJoin.AxisSpan axis, double perpInFrame) = RoomMergePair.ShiftBackFromFrontLine(pair, reversed, Mm(200));

        Assert.True(axis.ShiftNormal.Y < 0);
        Assert.Equal(150, UnitManager.FootToWholeMm(perpInFrame));
        Assert.Equal(-150, UnitManager.FootToWholeMm(axis.PerpOffset));
    }

    // A wall a parent already stands within 300 mm of is the pair's own wall: the strict 300 mm test leaves it to the ordinary near-wall check.
    // A wall that no parent is that close to is a new obstacle and blocks the moved axis closer than 300 mm to it.
    [Theory]
    [InlineData(100, 150, 120, null)]
    [InlineData(400, 450, 280, "other-wall 100")]
    public void FrontShiftWallRejectionSkipsOnlyTheWallAParentAlreadyStandsNear(int firstMm, int secondMm, int movedMm, string? expected)
    {
        MergeFrame pair = MergeFrame.Create(Line(1, firstMm), Line(2, secondMm));

        Assert.Equal(expected, RoomMergePair.GetFrontShiftWallRejection(pair, pair.CreateSpanAtOffset(Mm(movedMm)), [Wall(0, 100)]));
    }

    // The moved axis (y = -50) stands 280 mm from a wall at y = -330 that the ordinary 250 mm near-wall limit allows: the 300 mm test refuses it.
    [Fact]
    public void StageElevenRefusesFrontShiftedAxisCloserThanFloorToAnotherWall()
    {
        using var scope = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 120, wallAhead: 250, wallBehind: 250);
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0), Line(2, 100), Line(9, -250, -1, 2000)],
            Context(new DimensionReferenceCounter(), [Wall(-330, 100)]));

        // Without the wall the parents merge at y = -50 (StageElevenMovesAxisBackToFrontFloorFromOpposingLineAhead); with it that axis is refused.
        Assert.DoesNotContain(result, line => Position(line) == -50);
    }

    // Re-scoring against the opposing line changes the chosen axis, allowing all three close lines to merge as a single result.
    [Fact]
    public void StageElevenRescoresAgainstAnOpposingLineBeforeChoosingTheMerge()
    {
        // The perpendicular merge limit (120 mm) lets the two parents merge but keeps the opposing line, 150 mm and farther from them, out of the merge.
        using var scope = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 120);
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0), Line(2, 100), Line(9, -250, -1, 2000)],
            Context(new DimensionReferenceCounter(), [Wall(-700, 100)]));

        Assert.Equal(2, result.Count);
        DimLine merged = Assert.Single(result, line => line.OwnBoundaryElementIds.Count == 2);
        Assert.Equal([1L, 2L], merged.OwnBoundaryElementIds.Select(static id => id.Value).Order());
        Assert.Equal(-50, UnitManager.FootToWholeMm(merged.PerpOffset * merged.ShiftNormal.Y));
        Assert.Contains(result, line => line.TraceId == 9);
    }

    [Fact]
    public void FloorIsCappedWhenBothSideLimitsAreBelowIt()
    {
        using var scope = new PairMinScoreScope(wallAhead: 250, wallBehind: 250);
        MergeFrame pair = MergeFrame.Create(Line(1, 100), Line(2, -150) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });

        Assert.Equal(-250, (int)UnitManager.FootToWholeMm(RoomMergePair.FindWallFloorOffset(pair, [Wall(0, 100)]).Perp!.Value));
    }

    // The candidate axis (FindWallFloorOffset) and the axis check (PlanWallAxes.FindBlockingParallelWall) share one near-parents rule:
    // an offered floor axis is never blocked by the wall it was made for, whichever way the merged line points.
    [Theory]
    [InlineData(50, -50)]
    [InlineData(100, -150)]
    [InlineData(299, -100)]
    [InlineData(-200, 250)]
    [InlineData(-299, 299)]
    public void OfferedFloorAxisIsNeverBlockedByItsOwnWall(int firstMm, int secondMm)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        PlanWallAxes.Axis[] walls = [Wall(0, 100)];
        MergeFrame pair = MergeFrame.Create(Line(1, firstMm), Line(2, secondMm) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });
        double? perp = RoomMergePair.FindWallFloorOffset(pair, walls).Perp;

        Assert.NotNull(perp);
        foreach (int sign in new[] { 1, -1 })
        {
            Assert.Null(PlanWallAxes.FindBlockingParallelWall(pair.CreateSpanAtOffset(perp!.Value), pair.Frame.Span, pair.ItemSpan, walls, 500, 250, sign));
        }
    }

    [Fact]
    public void RejectedPairLogsEveryAxisInsteadOfOnlyLastFailure()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 100), Line(2, 200)],
            Context(new DimensionReferenceCounter(), own: [Wall(-10000, 1)]));
        Assert.Equal(2, result.Count);
        string stay = DimLineJournal.Lines.First(text => text.Contains("stay axis"));
        Assert.Contains("axis 150 [wall-axis", stay);
        Assert.Contains("axis 200 [wall-axis", stay);
        Assert.DoesNotContain("axis 700", stay);
    }

    [Fact]
    public void LowScoreOfWallValidPositionDoesNotEnableShift()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 100);
        DimLineJournal.Lines.Clear();
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 660)], Context(new DimensionReferenceCounter(), [Wall(0, 100)])).Count);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("shift"));
    }

    [Fact]
    public void ValidOrdinaryPairIsChosenBeforeShiftedPair()
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 60), Line(2, 260), Line(3, 460)], Context(new DimensionReferenceCounter(), [Wall(0, 100)]));
        // The first admissible high-scoring midpoint belongs to the two lines farther from the wall.
        Assert.Contains("#2+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.DoesNotContain(" shift", DimLineJournal.Lines.First(text => text.Contains("→")));
    }
}

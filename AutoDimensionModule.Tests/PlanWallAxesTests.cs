using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Запросы к осям стен (PlanWallAxes): зазор до оси и до грани, свои стены, прижим, стена между линиями, ось склейки.
public class PlanWallAxesTests
{
    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static PlanWallAxes.Axis VerticalAxis(
        double x, double halfWidth = 0, double y = -20, double length = 40, long hostId = 0) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth, hostId);

    [Fact]
    public void AxisHitKeepsNearerWall()
    {
        double? distance = PlanWallAxes.NearestAxisHit(
            Line(),
            5,
            new XYZ(0, 1, 0),
            [HorizontalWall(10), HorizontalWall(4)]);

        Assert.Equal(4.0, distance.GetValueOrDefault(), 6);
    }

    [Fact]
    public void AxisGapMmRoundsToWholeMillimeters()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(1829, gapMm);
    }

    // Стену позади оси луч не видит: зазор новой оси склейки смотрит только вперёд.
    [Fact]
    public void AxisGapMmIgnoresWallBehindAxis()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(perpOffset: 3), [HorizontalWall(2), HorizontalWall(6)]);

        Assert.Equal(914, gapMm);
    }

    [Fact]
    public void AxisGapMmTakesMinimumInteriorStation()
    {
        // 2500 мм → 3 равные части (~833 мм). Ближняя стена на дальнем стыке.
        // Стена на отметке 1000 мм от начала в пробу не попадает.
        double lengthFt = UnitManager.MmToFoot(2500);
        double joint = lengthFt * 2.0 / 3.0;
        PlanWallAxes.Axis far = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), lengthFt + 2, 0);
        PlanWallAxes.Axis atJoint = new(new XYZ(joint - 0.15, 2, 0), new XYZ(1, 0, 0), 0.3, 0);
        PlanWallAxes.Axis atFixedStep = new(new XYZ(UnitManager.MmToFoot(1000) - 0.05, 1, 0), new XYZ(1, 0, 0), 0.1, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(alongMax: lengthFt), [far, atJoint, atFixedStep]);

        Assert.Equal(610, gapMm);
    }

    [Fact]
    public void AxisGapMmIgnoresEndpoints()
    {
        PlanWallAxes.Axis atStart = new(new XYZ(-0.2, 1, 0), new XYZ(1, 0, 0), 0.5, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(), [atStart, HorizontalWall(6)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmOnShortLineUsesMiddle()
    {
        // 6 футов ≈ 1829 мм → две части, единственный стык в середине. Стена у конца не пробуется.
        PlanWallAxes.Axis atMiddle = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), 5, 0);
        PlanWallAxes.Axis atStep = new(new XYZ(4.5, 2, 0), new XYZ(1, 0, 0), 2, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(alongMax: 6), [atMiddle, atStep]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmIsMaxWhenNoWall()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(), []);

        Assert.Equal(int.MaxValue, gapMm);
    }

    // Линия y = 0, нормаль +Y. Вперёд — грань на 1,5 футах (457 мм); стена сзади (3,5 фута) не учитывается.
    [Fact]
    public void FaceGapMmLooksOnlyAlongShiftNormal()
    {
        int gapMm = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(2, halfWidth: 0.5), HorizontalWall(-4, halfWidth: 0.5)]);

        Assert.Equal(457, gapMm);
    }

    [Theory]
    [InlineData(6, 1676)]
    [InlineData(30, 4530)]
    public void FaceGapMmWeightsDepthByWallOverlap(double farWallFt, int expectedMean)
    {
        PlanWallAxes.Axis pier = new(new XYZ(2.8, 1, 0), new XYZ(1, 0, 0), 1, 0);

        int gapMm = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(farWallFt), pier]);

        Assert.Equal(expectedMean, gapMm);
    }

    [Fact]
    public void FaceGapMmWeightsOpenPartByItsLength()
    {
        PlanWallAxes.Axis pier = new(new XYZ(2.8, 1.5, 0), new XYZ(1, 0, 0), 1, 0.5);

        Assert.Equal(4530, PlanWallAxes.FaceGapMm(Line(), [pier]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void FaceGapMmWeightsShortWallOnShortLine(double lengthFt)
    {
        PlanWallAxes.Axis pier = new(new XYZ(lengthFt / 2 - 0.1, 1.5, 0), new XYZ(1, 0, 0), 0.2, 0.5);

        double expected = 5000 - (5000 - 304.8) * 0.2 / lengthFt;
        Assert.Equal((int)Math.Round(expected), PlanWallAxes.FaceGapMm(Line(alongMax: lengthFt), [pier]));
    }

    [Fact]
    public void FaceGapMmPrefersCleanFrontOverBumpy()
    {
        PlanWallAxes.Axis bump = new(new XYZ(2.8, 1, 0), new XYZ(1, 0, 0), 1, 0);

        int clean = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(6)]);
        int bumpy = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(6), bump]);

        Assert.Equal(1829, clean);
        Assert.True(clean > bumpy);
    }

    [Fact]
    public void FaceGapMmIsMaxWhenNoWallAheadAtAnyDistance()
    {
        Assert.Equal(int.MaxValue, PlanWallAxes.FaceGapMm(Line(), []));
        Assert.Equal(int.MaxValue, PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(-2)]));
    }

    // Стена на 30 футов впереди — всё же стена: глубина обрезается до MaxFaceGapMm (g = 1), а не «нет стены».
    [Fact]
    public void FaceGapMmCapsFarWallAtMaxFaceGap()
        => Assert.Equal(DimLineScore.MaxFaceGapMm, PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(30), HorizontalWall(-30)]));

    // 2 фута = 610 мм при нулевой полутолщине.
    [Fact]
    public void FaceGapMmMeasuresToWallFace()
        => Assert.Equal(610, PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(2)]));

    [Fact]
    public void OwnParallelWallHoldsNewAxisWithinTheLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis wall = HorizontalWall(0);
        XYZ normal = Line().ShiftNormal;

        Assert.Null(PlanWallAxes.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit), limit));
        Assert.Null(PlanWallAxes.FarOwnWall([wall], normal, -UnitManager.MmToFoot(limit), limit));
        Assert.Equal(wall, PlanWallAxes.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit + 1), limit)?.Wall);
    }

    [Fact]
    public void EveryOwnParallelWallHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis near = HorizontalWall(0);
        PlanWallAxes.Axis opposite = HorizontalWall(UnitManager.MmToFoot(limit + 500));

        Assert.Equal(opposite, PlanWallAxes.FarOwnWall([near, opposite], Line().ShiftNormal, 0, limit)?.Wall);
    }

    [Fact]
    public void PerpendicularOwnWallDoesNotHold()
    {
        PlanWallAxes.Axis end = VerticalAxis(x: 1000);

        Assert.Null(PlanWallAxes.FarOwnWall([end], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
        Assert.Null(PlanWallAxes.FarOwnWall([], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
    }

    [Fact]
    public void PerpShiftPastParallelWallAxisIsForbidden()
    {
        RoomLineCornerJoin.AxisSpan line = Line();
        PlanWallAxes.Axis wall = HorizontalWall(0);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void ShiftIsFreeWhenParallelWallDoesNotOverlap()
    {
        PlanWallAxes.Axis far = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        Assert.Null(PlanWallAxes.NearestParallelAxisPerp(Line(), [far]));
    }

    [Fact]
    public void NegativeDirectionStillUsesWallAxis()
    {
        var line = new RoomLineCornerJoin.AxisSpan(new XYZ(-1, 0, 0), new XYZ(0, -1, 0), 0, 10, 0);
        PlanWallAxes.Axis wall = new(new XYZ(-20, 0, 0), new XYZ(1, 0, 0), 40, 0.1);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void CloserWallWithoutOverlapLosesToFartherOverlap()
    {
        PlanWallAxes.Axis beside = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        PlanWallAxes.Axis under = new(new XYZ(-10, 5, 0), new XYZ(1, 0, 0), 40, 0.1);
        Assert.Equal(5, PlanWallAxes.NearestParallelAxisPerp(Line(), [beside, under]));
    }

    [Fact]
    public void MovingAwayIsAllowedEvenInsideTheLimit()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 200), Span(0, 3000, 400), [ParallelWall(0)], 500));
    }

    [Fact]
    public void MovingCloserThanPairPriorIsBlockedEvenInsideTheLimit()
    {
        // Обе были в 200 мм — к стене до 100 мм нельзя: ближе прежнего зазора пары.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 100), Span(0, 3000, 200), Span(0, 3000, 200), [ParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(200, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerAlreadyAtNewGapAllowsMovedLineInsideTheLimit()
    {
        // Сосед уже в 300 мм (< 500), стена перекрывает обе; сдвиг на его ось не ближе — можно.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 0), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500));
    }

    [Fact]
    public void PartnerAlreadyCloserDoesNotAllowCloserThanThatGap()
    {
        // Сосед в 300 мм; новая ось в 200 мм — ближе прежнего зазора пары.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, -100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(300, block?.BoundMm);
        Assert.Equal(200, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerOnWallAxisDoesNotZeroTheLimit()
    {
        // Сосед на оси стены (prior 0) порог не ослабляет — к стене до 100 мм нельзя.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(150, false)]
    [InlineData(99, true)]
    [InlineData(-100, true)]
    public void ExistingGapBelowFloorCanBePreservedButNotReduced(int target, bool blocked)
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, target), Span(0, 3000, 600), Span(3000, 5000, 100), [LongParallelWall(0)], 500, 300);
        Assert.Equal(blocked, block is not null);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(500)]
    public void AxisClearanceDoesNotSubtractWallHalfWidth(int halfWidthMm)
    {
        PlanWallAxes.Axis wall = LongParallelWall(0) with { HalfWidth = UnitManager.MmToFoot(halfWidthMm) };
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 350), Span(0, 3000, 350), Span(3000, 5000, 450), [wall], 500, 300));
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 250), Span(0, 3000, 350), Span(3000, 5000, 450), [wall], 500, 300);
        Assert.Equal(250, UnitManager.FootToWholeMm(block!.Value.Gap));
        Assert.Equal(350, block.Value.BoundMm);
    }

    [Fact]
    public void HardFloorAllowsExactlyTheFloor()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 300), Span(0, 3000, 600), Span(3000, 5000, 300), [LongParallelWall(0)], 500, 300));
    }

    [Fact]
    public void HardFloorIgnoresWallWithoutOverlap()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 100), [Wall(100000, 2000, 0)], 500, 300));
    }

    [Fact]
    public void MovingAwayBelowFloorIsAllowed()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 150), Span(0, 3000, 100), Span(3000, 5000, 150), [LongParallelWall(0)], 500, 300));
    }

    [Fact]
    public void FloorAboveLimitRaisesTheBoundAndTheCrossingBound()
    {
        // Пол 700 мм выше порога 500 мм: новый отступ не меньше 700, прежние 600 сохраняются, переход через стену — тоже 700.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 600), Span(0, 3000, 900), Span(0, 3000, 600), [ParallelWall(0)], 500, 700));
        Assert.Equal(700, PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 600), Span(0, 3000, 900), Span(0, 3000, 800), [ParallelWall(0)], 500, 700)?.BoundMm);
        Assert.Equal(700, PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, -600), Span(0, 3000, 200), Span(0, 3000, -600), [ParallelWall(0)], 500, 700)?.BoundMm);
    }

    [Fact]
    public void HardFloorIsNotCheckedWhenNothingMoves()
    {
        // Обе линии на месте на 100 мм от стены: склейка ничего не двигает, пол не читается.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 100), Span(3000, 5000, 100), [LongParallelWall(0)], 500, 300));
    }

    [Fact]
    public void WallLongerThanLineStillBlocks()
    {
        // Обе уходили с 600 мм — длинная стена не отменяет порог.
        var wall = new PlanWallAxes.Axis(
            new XYZ(UnitManager.MmToFoot(-5000), UnitManager.MmToFoot(-300), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(13000), 0, 9);

        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 600), [wall], 500);

        Assert.Equal(9, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void SameShiftMergeAxisIsTheFartherLine()
    {
        DimLine far = ShiftLine(XYZ.BasisY, 600, 5);
        DimLine near = ShiftLine(XYZ.BasisY, 0, 20);
        MergeFrame pair = MergeFrame.Of(near, far);

        Assert.Equal(pair.ItemPerpOffset, pair.AxisPerp);
        Assert.NotEqual(pair.Frame.PerpOffset, pair.AxisPerp);
    }

    [Fact]
    public void OpposingShiftMergeAxisIsTheMiddle()
    {
        MergeFrame pair = MergeFrame.Of(ShiftLine(XYZ.BasisY, 0), ShiftLine(XYZ.BasisY.Negate(), 600));

        Assert.Equal(pair.MidPerpOffset, pair.AxisPerp);
    }

    [Theory]
    [InlineData(6, 1676)]
    [InlineData(30, 4530)]
    public void AxisMeanGapMmWeightsDepthByWallOverlap(double farWallFt, int expectedMean)
    {
        PlanWallAxes.Axis pier = new(new XYZ(2.8, 1, 0), new XYZ(1, 0, 0), 1, 0);

        Assert.Equal(305, PlanWallAxes.AxisGapMm(Line(), [HorizontalWall(farWallFt), pier]));
        Assert.Equal(expectedMean, PlanWallAxes.AxisMeanGapMm(Line(), [HorizontalWall(farWallFt), pier]));
        Assert.Equal(int.MaxValue, PlanWallAxes.AxisMeanGapMm(Line(), []));
    }

    // Нормаль под 45° (Y − X = 0): вверх/влево не определено, приоритета нет — сторона по большей глубине.
    [Fact]
    public void OpposeSideOnDiagonalUsesDeeperSide()
    {
        double s = Math.Sqrt(0.5);
        XYZ direction = new(s, -s, 0);
        XYZ normal = new(s, s, 0);
        DimLine frame = new(direction, normal, 0, 10, 0, []);
        DimLine item = new(direction, normal.Negate(), 0, 5, 0, []);
        PlanWallAxes.Axis Wall(double perpFt) => new(normal * perpFt - direction * 10, direction, 40, 0);

        (int side, string note) = RoomMergePair.OpposeSide(MergeFrame.Of(frame, item), [Wall(1), Wall(-10)]);

        Assert.Equal(-1, side);
        Assert.DoesNotContain("priority", note);
    }

    // Стена внизу на 10 футов (3048 мм). Рама −Y, вверх 1829 > 1500 — нормаль вверх по приоритету, хотя вниз глубже.
    // Рама +Y, вверх 305 ≤ 1500 — по большей средней глубине: вниз. Side — относительно нормали рамы.
    [Theory]
    [InlineData(-1, 6, -1, "-Y:3048priority->+Y:1829")]
    [InlineData(1, 1, -1, "+Y:305<-Y:3048")]
    public void OpposeSidePrefersUpWhenDeepElseDeeperSide(int frameNormalY, double upWallFt, int expectedSide, string expectedNote)
    {
        XYZ frameNormal = new(0, frameNormalY, 0);
        MergeFrame pair = MergeFrame.Of(ShiftLine(frameNormal, 0), ShiftLine(frameNormal.Negate(), 0, 5));

        (int side, string note) = RoomMergePair.OpposeSide(pair, [HorizontalWall(upWallFt), HorizontalWall(-10)]);

        Assert.Equal(expectedSide, side);
        Assert.Equal(expectedNote, note);
    }

    private static DimLine ShiftLine(XYZ normal, double perpMm, double lengthFt = 10) =>
        new(XYZ.BasisX, normal, 0, lengthFt, UnitManager.MmToFoot(perpMm), []);

    [Fact]
    public void CrossingWallAxisTakesFullLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, -400), Span(0, 3000, 200), Span(0, 3000, -400), [ParallelWall(0)], 500);

        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(400, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void UnmovedLineAndWallBesideMovedLineDoNotBlock()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 0), Span(0, 2500, 0), Span(2600, 5000, 300), [ParallelWall(40)], 500));
    }

    [Fact]
    public void WallAtLimitIsAllowed()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 0), [ParallelWall(-500)], 500));
    }

    [Fact]
    public void WallOutsideTheOldBandStillBlocksInsideTheLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 0), Span(0, 3000, 100), [ParallelWall(800)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void WallBetweenAxisAndMovedLineBlocksFarFromAxis()
    {
        // Ось на y = 0, линия уходит с 1200: стена на y = 600 в 600 мм от оси (дальше порога) всё равно между ними.
        Assert.Equal(7, PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(600)])?.HostId);
    }

    [Fact]
    public void WallBetweenIgnoresWallBesideOrWithoutOverlapOrUnmovedLine()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(2600, 5000, 1200), [ParallelWall(600)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 0), [ParallelWall(0)]));
    }

    [Fact]
    public void WallBetweenIsStrict()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(0)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(1200)]));
    }

    // Порог WallBetweenMaxMm (1000 мм): перекрытие 1000 мм и меньше не блокирует, больше — блокирует.
    [Theory]
    [InlineData(500, false)]
    [InlineData(1000, false)]
    [InlineData(1100, true)]
    [InlineData(3000, true)]
    public void WallBetweenBlocksOnlyAboveMaxMm(double wallLengthMm, bool blocked) =>
        Assert.Equal(blocked, PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, wallLengthMm, 600)]) is not null);

    // Стены считаются вместе, перекрытое дважды не складывается: две стены по 600 мм со сдвигом 400 покрывают 1000 — ровно порог, не блокирует.
    [Fact]
    public void WallBetweenCountsOverlappingWallsOnce()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 600, 600), Wall(400, 600, 600)]));
        Assert.NotNull(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 600, 600), Wall(400, 700, 600)]));
    }

    // Без стен между осями — +1; стена между — 0, пока покрытие не больше порога; выше порога — −1.
    [Fact]
    public void WallBetweenShareIsOneWithoutAnyWallBetween()
    {
        Assert.Equal(1, PlanWallAxes.WallBetweenShare(Span(0, 3000, 0), Span(0, 3000, 1200), []));
        Assert.Equal(1, PlanWallAxes.WallBetweenShare(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
    }

    [Theory]
    [InlineData(600, 0)]
    [InlineData(1100, -1)]
    public void WallBetweenShareIsZeroOrMinusOneWhenWallIsBetween(double wallLengthMm, double expected) =>
        Assert.Equal(expected, PlanWallAxes.WallBetweenShare(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, wallLengthMm, 600)]));

    private static RoomLineCornerJoin.AxisSpan Span(double alongMinMm, double alongMaxMm, double perpMm) =>
        Line(UnitManager.MmToFoot(alongMinMm), UnitManager.MmToFoot(alongMaxMm), UnitManager.MmToFoot(perpMm));

    private static PlanWallAxes.Axis Wall(double alongMm, double lengthMm, double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(alongMm), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(lengthMm),
            0,
            7);

    private static PlanWallAxes.Axis ParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(2000),
            0,
            7);

    private static PlanWallAxes.Axis LongParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(-1000), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(8000),
            0,
            7);

    private static PlanWallAxes.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}

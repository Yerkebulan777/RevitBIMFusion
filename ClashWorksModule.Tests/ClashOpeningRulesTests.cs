using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

// The order of the opening rules over measured facts: the one refusal a clash gets when more than one would apply.
public sealed class ClashOpeningRulesTests
{
    private const double FeetPerMm = 1 / 304.8;
    private const string AlongSlab = "Труба или воздуховод вдоль перекрытия: отверстие запрещено.";
    private const string WrongCategory = "Отверстия только для ВК, ОВ, оборудования и заданий из связи.";
    private const string StopsShortText = "Элемент не проходит конструкцию насквозь: отверстие запрещено.";

    private static readonly ClashOpeningSettings Settings = new();

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Duct), true, 0, 0, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), true, 0, 0.04, true)] // laid to fall
    [InlineData(nameof(ClashOpeningServiceKind.Duct), false, 0, 0, false)] // the same run through a wall
    [InlineData(nameof(ClashOpeningServiceKind.Duct), true, 0, 1, false)] // a tee with a vertical branch
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), true, 0, 0, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Tray), true, 0, 0, false)]
    public void OnlyALevelPipeOrDuctOnASlabRunsAlongIt(string kind, bool onFloor, double firstAxisZ, double secondAxisZ, bool along)
    {
        var clash = Clash(Enum.Parse<ClashOpeningServiceKind>(kind), 200, 200) with { HostIsFloor = onFloor, ServiceAxesZ = [firstAxisZ, secondAxisZ] };

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefuseClash(clash, Settings, FeetPerMm);

        Assert.Equal(along ? AlongSlab : null, refusal?.Message);
        Assert.Equal(along, refusal?.Forbidden == true);
    }

    [Fact]
    public void RunWithoutADirectionIsNotJudgedToLieAlongTheSlab()
    {
        var clash = Clash(ClashOpeningServiceKind.Duct, 200, 200) with { HostIsFloor = true };

        Assert.Null(ClashOpeningRules.RefuseClash(clash, Settings, FeetPerMm));
    }

    [Fact]
    public void AlongSlabIsRefusedBeforeTheSizeOfTheRun()
    {
        var run = Clash(ClashOpeningServiceKind.Duct, 4000, 200) with { HostIsFloor = true, ServiceAxesZ = [0, 0] };

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefuseClash(run, Settings, FeetPerMm);

        Assert.Equal(AlongSlab, refusal?.Message);
    }

    [Fact]
    public void TrayKeepsTheRefusalOfThePlanInsteadOfOneAboutItsSize() =>
        Assert.Null(ClashOpeningRules.RefuseClash(Clash(ClashOpeningServiceKind.Tray, 4000, 200), Settings, FeetPerMm));

    [Fact]
    public void EquipmentStoppingShortKeepsTheRefusalOfThePlanInsteadOfOneAboutItsSize() =>
        Assert.Null(ClashOpeningRules.RefuseClash(Clash(ClashOpeningServiceKind.Equipment, 4000, 200, minZMm: 0, maxZMm: 100), Settings, FeetPerMm));

    [Theory]
    [InlineData(1800, 2400, null)] // exactly 3000 mm
    [InlineData(3100, 100, "Диагональ коллизии превышает 3000 мм.")]
    public void LongClashIsLeftByHandByItsDiagonal(double widthMm, double heightMm, string? message)
    {
        var pipe = Clash(ClashOpeningServiceKind.Pipe, widthMm, heightMm);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefuseClash(pipe, Settings, FeetPerMm);

        Assert.Equal(message, refusal?.Message);
        Assert.False(refusal?.Forbidden == true);
    }

    [Fact]
    public void NewOpeningForATrayIsForbidden()
    {
        ClashOpeningRefusal? refusal = RefuseNewPlan(Clash(ClashOpeningServiceKind.Pipe, 200, 200), Clash(ClashOpeningServiceKind.Tray, 200, 200));

        Assert.Equal(WrongCategory, refusal?.Message);
        Assert.True(refusal?.Forbidden == true);
    }

    [Fact]
    public void CategoryIsRefusedBeforeEquipmentThatStopsShort()
    {
        ClashOpeningFacts pipe = Clash(ClashOpeningServiceKind.Pipe, 200, 200);
        ClashOpeningFacts tray = Clash(ClashOpeningServiceKind.Tray, 200, 200);
        ClashOpeningFacts sunk = Clash(ClashOpeningServiceKind.Equipment, 200, 200, minZMm: 0, maxZMm: 100);

        Assert.Equal(StopsShortText, RefuseNewPlan(pipe, sunk)?.Message);
        Assert.Equal(WrongCategory, RefuseNewPlan(pipe, tray, sunk)?.Message);
    }

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), true, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Duct), true, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), false, false)] // a fitting is shorter than the host
    public void RunEndingInsideTheHostIsForbidden(string kind, bool isRun, bool refused)
    {
        ClashOpeningFacts stub = Clash(Enum.Parse<ClashOpeningServiceKind>(kind), 200, 200, minZMm: 0, maxZMm: 100) with { IsRun = isRun };

        ClashOpeningRefusal? refusal = RefuseNewPlan(stub);

        Assert.Equal(refused ? StopsShortText : null, refusal?.Message);
        Assert.Equal(refused, refusal?.Forbidden == true);
    }

    [Fact]
    public void LinkedTaskShallowerThanTheHostIsTaken()
    {
        ClashOpeningFacts sunk = Clash(ClashOpeningServiceKind.Task, 200, 200, minZMm: 0, maxZMm: 100);

        Assert.Null(ClashOpeningRules.RefuseClash(sunk, Settings, FeetPerMm));
        Assert.Null(RefuseNewPlan(sunk));
    }

    // Revit still reports an intersection for an overlap under the 1 mm tolerance, so such a task gets this far.
    [Fact]
    public void LinkedTaskThatOnlyTouchesTheHostIsRefusedButNeverForbidden()
    {
        ClashOpeningFacts touching = Clash(ClashOpeningServiceKind.Task, 200, 200, minZMm: 199.5, maxZMm: 300);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefuseClash(touching, Settings, FeetPerMm);

        Assert.Equal("Задание не заходит в конструкцию. Исправьте его в связи.", refusal?.Message);
        Assert.False(refusal?.Forbidden == true);
    }

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Task), true, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), false, false)] // only a task has to be a box
    public void LinkedElementThatIsNotABoxIsNoTask(string kind, bool isBox, bool refused)
    {
        ClashOpeningFacts clash = Clash(Enum.Parse<ClashOpeningServiceKind>(kind), 200, 200) with { IsBox = isBox };

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefuseClash(clash, Settings, FeetPerMm);

        Assert.Equal(refused, refusal is not null);
        Assert.False(refusal?.Forbidden == true);
    }

    [Fact]
    public void WhatIsInPlaceIsJudgedNeitherByCategoryNorBySize()
    {
        ClashOpeningFacts tray = Clash(ClashOpeningServiceKind.Tray, 200, 200);
        ClashOpeningFacts sunk = Clash(ClashOpeningServiceKind.Equipment, 200, 200, minZMm: 0, maxZMm: 100);
        var inPlace = new ClashOpeningPlanFacts(ClashOpeningMode.Opening, [tray, sunk], Sized(4000, 4000), PlacesNew: false, true, NoEdgeRule);

        Assert.Null(ClashOpeningRules.RefusePlan(inPlace, Settings, FeetPerMm));
    }

    [Theory]
    [InlineData(nameof(ClashOpeningMode.Opening), 1800, 2400, null)] // exactly 3000 mm
    [InlineData(nameof(ClashOpeningMode.Opening), 3000, 3000, "Диагональ отверстия превышает 3000 мм. Сделайте вручную.")]
    [InlineData(nameof(ClashOpeningMode.Task), 3000, 3000, "Диагональ задания превышает 3000 мм. Сделайте вручную.")]
    public void OversizedOpeningIsLeftByHand(string mode, double widthMm, double heightMm, string? message)
    {
        var plan = new ClashOpeningPlanFacts(Enum.Parse<ClashOpeningMode>(mode), [Clash(ClashOpeningServiceKind.Pipe, 200, 200)], Sized(widthMm, heightMm), PlacesNew: true, true, NoEdgeRule);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefusePlan(plan, Settings, FeetPerMm);

        Assert.Equal(message, refusal?.Message);
        Assert.False(refusal?.Forbidden == true);
    }

    [Theory]
    [InlineData(0, 30, 40, null)] // off
    [InlineData(50, 30, 40, null)] // exactly 50 mm
    [InlineData(60, 30, 40, "Диагональ отверстия меньше 60 мм. Сделайте вручную.")]
    public void UndersizedOpeningIsLeftByHand(double minMm, double widthMm, double heightMm, string? message)
    {
        var plan = new ClashOpeningPlanFacts(ClashOpeningMode.Opening, [Clash(ClashOpeningServiceKind.Pipe, 20, 20)], Sized(widthMm, heightMm), PlacesNew: true, true, NoEdgeRule);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefusePlan(plan, Settings with { MinOpeningDiagonalMm = minMm }, FeetPerMm);

        Assert.Equal(message, refusal?.Message);
    }

    // A 200×200 opening at (x, y) in a 1000×1000 host, with a 100 mm margin.
    [Theory]
    [InlineData(400, 400, true)] // in the middle
    [InlineData(100, 100, true)] // exactly at the margin
    [InlineData(99, 400, false)] // left edge
    [InlineData(400, 701, false)] // top edge
    [InlineData(-50, 400, false)] // across the edge
    [InlineData(-500, 400, false)] // wholly outside, far from every edge
    [InlineData(1400, 400, false)] // the same past the other side
    public void OpeningKeepsItsMarginFromTheHostEdges(double xMm, double yMm, bool kept)
    {
        var opening = new Box3D(xMm * FeetPerMm, yMm * FeetPerMm, 0, (xMm + 200) * FeetPerMm, (yMm + 200) * FeetPerMm, 1);

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, Outline((0, 0), (1000, 0), (1000, 1000), (0, 1000)), 100 * FeetPerMm, isWall: false));
    }

    // A slanted edge: the corner of the grown opening decides, not the box around the edge.
    [Theory]
    [InlineData(100, true)]
    [InlineData(400, false)]
    public void SlantedEdgeIsJudgedByItsLine(double xMm, bool kept)
    {
        var opening = new Box3D(xMm * FeetPerMm, xMm * FeetPerMm, 0, (xMm + 100) * FeetPerMm, (xMm + 100) * FeetPerMm, 1);

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, Outline((0, 0), (1000, 0), (0, 1000)), 50 * FeetPerMm, isWall: false));
    }

    // An L-shaped slab: the line of an inner edge runs across an opening that the edge itself does not reach.
    [Theory]
    [InlineData(100, 400, true)]
    [InlineData(650, 650, false)] // in the notch
    public void OnlyTheEdgeItselfCountsNotItsLine(double xMm, double yMm, bool kept)
    {
        var opening = new Box3D(xMm * FeetPerMm, yMm * FeetPerMm, 0, (xMm + 200) * FeetPerMm, (yMm + 200) * FeetPerMm, 1);
        ClashPlanEdge[] slab = Outline((0, 0), (1000, 0), (1000, 500), (500, 500), (500, 1000), (0, 1000));

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, slab, 100 * FeetPerMm, isWall: false));
    }

    // A join can split a side into parts: where two parts meet is no edge, where only one of them runs it still is.
    [Theory]
    [InlineData(400, true)] // across the seam of both parts
    [InlineData(850, false)] // above the right part
    public void SeamBetweenFacePartsIsNotAnEdge(double yMm, bool kept)
    {
        var opening = new Box3D(400 * FeetPerMm, yMm * FeetPerMm, 0, 600 * FeetPerMm, (yMm + 100) * FeetPerMm, 1);
        ClashPlanEdge[] side =
        [
            .. Outline((0, 0), (500, 0), (500, 1000), (0, 1000)),
            .. Outline((500, 200), (1000, 200), (1000, 700), (500, 700)),
        ];

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, side, 50 * FeetPerMm, isWall: true));
    }

    // A wall's margin is measured from its ends only: its top and bottom are not judged.
    [Theory]
    [InlineData(true, 400, 950, true)] // across the top
    [InlineData(true, 400, 970, true)] // mostly above the top
    [InlineData(true, 400, -80, true)] // mostly below the base
    [InlineData(true, 50, 400, false)] // near an end
    [InlineData(true, 50, 970, false)] // near an end, mostly above the top
    [InlineData(true, 1100, 400, false)] // past an end
    [InlineData(false, 400, 900, false)] // a slab keeps the margin on every side
    public void WallKeepsTheMarginFromItsEndsOnly(bool isWall, double xMm, double yMm, bool kept)
    {
        var opening = new Box3D(xMm * FeetPerMm, yMm * FeetPerMm, 0, (xMm + 100) * FeetPerMm, (yMm + 100) * FeetPerMm, 1);
        ClashPlanEdge[] outline = Outline((0, 0), (1000, 0), (1000, 1000), (0, 1000));

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, outline, 100 * FeetPerMm, isWall));
    }

    // Steeper than 45 degrees is an end of the wall, a shallower slope is its top.
    [Theory]
    [InlineData(200, 470, true)] // under the gable slope
    [InlineData(200, 540, true)] // across the gable slope
    [InlineData(550, 200, true)] // clear of the leaning end
    [InlineData(650, 200, false)] // near the leaning end
    public void SlopeIsAnEndOrATopByItsAngle(double xMm, double yMm, bool kept)
    {
        var opening = new Box3D(xMm * FeetPerMm, yMm * FeetPerMm, 0, (xMm + 200) * FeetPerMm, (yMm + 100) * FeetPerMm, 1);
        ClashPlanEdge[] outline = Outline((0, 0), (1000, 0), (900, 500), (500, 700), (0, 500));

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, outline, 100 * FeetPerMm, isWall: true));
    }

    // Two joins split a side into three parts; the upper one comes first, so the covered stretches arrive out of order.
    [Theory]
    [InlineData(150, true)] // the lower seam
    [InlineData(650, true)] // the upper seam
    [InlineData(400, false)] // between them only the left part runs
    public void EverySeamOfASplitFaceIsSkipped(double yMm, bool kept)
    {
        var opening = new Box3D(400 * FeetPerMm, yMm * FeetPerMm, 0, 600 * FeetPerMm, (yMm + 100) * FeetPerMm, 1);
        ClashPlanEdge[] side =
        [
            .. Outline((0, 0), (500, 0), (500, 1000), (0, 1000)),
            .. Outline((500, 600), (900, 600), (900, 800), (500, 800)),
            .. Outline((500, 100), (900, 100), (900, 300), (500, 300)),
        ];

        Assert.Equal(kept, ClashOpeningRules.KeepsFromEdges(opening, side, 50 * FeetPerMm, isWall: true));
    }

    // At a corner the two sides of a wall differ in length, and the opening has to keep the margin on both.
    [Theory]
    [InlineData(-200, true)]
    [InlineData(100, false)] // the second side ends inside the opening
    [InlineData(900, false)] // the second side starts past the opening
    public void EverySideOfTheHostKeepsTheMargin(double secondSideStartMm, bool allowed)
    {
        var plan = new ClashOpeningPlanFacts(ClashOpeningMode.Opening, [Clash(ClashOpeningServiceKind.Pipe, 200, 200)], Sized(500, 500), PlacesNew: true, HostIsWall: true,
            () =>
            [
                Outline((-200, -200), (2000, -200), (2000, 1000), (-200, 1000)),
                Outline((secondSideStartMm, -200), (2000, -200), (2000, 1000), (secondSideStartMm, 1000)),
            ]);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefusePlan(plan, Settings with { WallEdgeMarginMm = 100 }, FeetPerMm);

        Assert.Equal(allowed, refusal is null);
    }

    [Theory]
    [InlineData(true, false)] // the wall margin is set, the edges are of a wall
    [InlineData(false, true)] // a floor has its own margin, here off
    public void EdgeMarginIsTheOneOfTheHost(bool isWall, bool allowed)
    {
        var plan = new ClashOpeningPlanFacts(ClashOpeningMode.Opening, [Clash(ClashOpeningServiceKind.Pipe, 200, 200)], Sized(500, 500),
            PlacesNew: true, isWall, () => [Outline((0, 0), (1000, 0), (1000, 1000), (0, 1000))]);

        ClashOpeningRefusal? refusal = ClashOpeningRules.RefusePlan(plan, Settings with { WallEdgeMarginMm = 100 }, FeetPerMm);

        Assert.Equal(allowed, refusal is null);
    }

    private static ClashPlanEdge[] Outline(params (double X, double Y)[] corners) =>
        [.. corners.Select((from, index) =>
        {
            (double X, double Y) to = corners[(index + 1) % corners.Length];
            return new ClashPlanEdge((from.X * FeetPerMm, from.Y * FeetPerMm), (to.X * FeetPerMm, to.Y * FeetPerMm));
        })];

    [Fact]
    public void ElementsThatNoLongerMeetCountAsSolvedNotForbidden()
    {
        Assert.Equal(ClashOpeningRefusalKind.NoIntersection, ClashOpeningRefusal.NoIntersection.Kind);
        Assert.False(ClashOpeningRefusal.NoIntersection.Forbidden);
        Assert.Equal("Элементы не пересекаются.", ClashOpeningRefusal.NoIntersection.Message);
    }

    private static ClashOpeningRefusal? RefuseNewPlan(params ClashOpeningFacts[] clashes) =>
        ClashOpeningRules.RefusePlan(new ClashOpeningPlanFacts(ClashOpeningMode.Opening, clashes, Sized(500, 500), PlacesNew: true, true, NoEdgeRule), Settings, FeetPerMm);

    // Edges cost a geometry read: a plan with no margin, or refused by an earlier rule, must not ask for them.
    private static IReadOnlyList<IReadOnlyList<ClashPlanEdge>> NoEdgeRule() =>
        throw new InvalidOperationException("Host edges were measured where no edge rule applies.");

    // The host faces are at Z 0 and 200 mm; a service through it runs from -10 to 210.
    private static ClashOpeningFacts Clash(ClashOpeningServiceKind kind, double widthMm, double heightMm, double minZMm = -10, double maxZMm = 210)
    {
        var body = new Box3D(0, 0, minZMm * FeetPerMm, widthMm * FeetPerMm, heightMm * FeetPerMm, maxZMm * FeetPerMm);
        return new(kind, body, (0, 200 * FeetPerMm), IsRun: false);
    }

    private static Box3D Sized(double widthMm, double heightMm) =>
        new(0, 0, -10 * FeetPerMm, widthMm * FeetPerMm, heightMm * FeetPerMm, 210 * FeetPerMm);
}

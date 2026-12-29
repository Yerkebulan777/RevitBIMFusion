using ClashWorksModule.Core;
using Xunit;
using CutResult = ClashWorksModule.Core.ClashOpeningDecision.CutResult;

namespace ClashWorksModule.Tests;

public sealed class ClashOpeningDecisionTests
{
    // A clash in a 200 mm wall, sized for a task in 50 mm steps.
    private static readonly ClashOpeningDecision.Sizing Wall = new(LevelElevation: 0, SizeStep: 50, ElevationStep: 0, IsWall: true);
    private static readonly Box3D Required = new(0, 0, -10, 45, 30, 10);
    private static readonly Box3D Sized = new(-2.5, -10, -10, 47.5, 40, 10);

    [Theory]
    [InlineData(55, 10, true)]
    [InlineData(56, 10, false)]
    [InlineData(55, 5, false)]
    public void BothBlockingPipesMustReachTheSameOpeningAndCrossTheSlab(double x, double top, bool allowed)
    {
        Box3D first = new(5, 25, -10, 10, 35, 10);
        Box3D second = new(x, 25, -10, x + 5, 35, top);
        Assert.Equal(allowed, ClashOpeningDecision.CanExpandForPipes(Required, [first, second], (-10, 10), 10, 0.001));
    }

    [Fact]
    public void EnlargingForTwoPipesKeepsTheOldOpening()
    {
        Box3D first = new(5, 25, -10, 10, 35, 10);
        Box3D second = new(40, 25, -10, 50, 40, 10);
        var input = new ClashOpeningDecision.Requirements(first.Union(second), 10, new(0, 5, 0, false));
        var existing = new ClashOpeningDecision.Candidate<int>(1, Required);
        var plan = ClashOpeningDecision.Plan<int>(input, [existing], _ => false);
        Assert.Same(existing, plan.Match);
        Assert.Empty(plan.Absorbed);
        Assert.Equal(new Box3D(0, 0, -10, 50, 40, 10), plan.Resolution.Sized);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-0.03, true)] // 3 % drainage fall
    [InlineData(0.42, true)] // just under 25°
    [InlineData(0.43, false)]
    [InlineData(-1, false)]
    public void ServiceRunningAlongASlabGetsNoOpening(double axisZ, bool expected) =>
        Assert.Equal(expected, ClashOpeningDecision.RunsAlongSlab(axisZ));

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), true)]
    [InlineData(nameof(ClashOpeningServiceKind.Duct), true)]
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), true)]
    [InlineData(nameof(ClashOpeningServiceKind.Task), true)]
    [InlineData(nameof(ClashOpeningServiceKind.Tray), false)]
    public void TraysAloneTakeNoOpening(string kind, bool expected) =>
        Assert.Equal(expected, ClashOpeningDecision.TakesOpening(Enum.Parse<ClashOpeningServiceKind>(kind)));

    [Fact]
    public void CoveredPipesDoNotTriggerAnotherTaskSearch()
    {
        var (match, needed) = ClashOpeningDecision.Fit<string>(
            [new(Required, Required, "task"), new(Required, Sized, null)],
            () => throw new InvalidOperationException("Unexpected neighbour search"), (-10, 10), sizedByTasks: true);

        Assert.Equal(2, match.Covered);
        Assert.Equal(ClashOpeningDecision.BlendTaskWithClearance(Required, Sized), needed);
        Assert.Single(match.Tasks);
    }

    [Fact]
    public void ATooSmallTaskOnlyCountsWhenNoNeighbourFits()
    {
        var (match, needed) = ClashOpeningDecision.Fit<string>(
            [new(Required, Required, "small"), new(Sized, Sized, null)],
            () => [("larger", Sized)], (-10, 10), sizedByTasks: true);

        Assert.Equal(2, match.Covered);
        Assert.Null(match.TooSmall);
        Assert.Equal(Sized, needed);
    }

    // The host faces are at Z -10 and 10.
    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), false, -10, 10, false)] // flush through
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), false, -200, 200, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), false, 9, 500, true)] // touches a face
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), false, -500, 5, true)] // sunk into the other face
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), false, -5, 5, true)] // buried
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, -10, 10, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, -5, 5, false)] // shallower than the host
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, 9, 500, false)] // sunk into a face
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, 10, 500, true)] // only touches a face
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, 10 - (2 / 304.8), 500, true)] // 2 mm in is still a touch
    [InlineData(nameof(ClashOpeningServiceKind.Task), false, 10 - (3 / 304.8), 500, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), false, 9, 500, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), true, -10, 10, false)] // a run through
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), true, -10, 5, true)] // a run ending inside
    [InlineData(nameof(ClashOpeningServiceKind.Duct), true, 9, 500, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Tray), true, -5, 5, false)] // refused by its category instead
    public void EquipmentAndRunsHaveToGoThroughAndATaskOnlyToReachIn(string kind, bool isRun, double minZ, double maxZ, bool expected) =>
        Assert.Equal(expected, ClashOpeningDecision.StopsShort(Enum.Parse<ClashOpeningServiceKind>(kind), isRun,
            new Box3D(0, 0, minZ, 1, 1, maxZ), (-10, 10), 0.001));

    [Theory]
    [InlineData(-500, -11, true)] // below the host
    [InlineData(11, 500, true)] // above it
    [InlineData(-500, -10, true)] // flush with a face
    [InlineData(10, 500, true)]
    [InlineData(-500, -5, false)] // sunk into a face
    [InlineData(5, 500, false)]
    [InlineData(-5, 5, false)] // buried
    [InlineData(-500, 500, false)] // through
    public void BodyLiesOutsideOnlyWithNothingBetweenTheHostFaces(double minZ, double maxZ, bool expected) =>
        Assert.Equal(expected, ClashOpeningDecision.LiesOutside(new Box3D(0, 0, minZ, 1, 1, maxZ), (-10, 10), 0.001));

    [Fact]
    public void FittingLiesAlongASlabOnlyWithEveryEndLevel()
    {
        Assert.True(ClashOpeningDecision.RunsAlongSlab(0, 0)); // a level elbow
        Assert.False(ClashOpeningDecision.RunsAlongSlab(0, -1)); // an elbow from a riser
        Assert.False(ClashOpeningDecision.RunsAlongSlab()); // no direction known
    }

    // Required spans X 0..45, Y 0..30; the host faces are at Z -10 and 10.
    [Theory]
    [InlineData(0, 45, -10, 10, nameof(ClashOpeningDecision.LinkedTaskFit.Fits))]
    [InlineData(-200, 300, -12, 12, nameof(ClashOpeningDecision.LinkedTaskFit.Fits))]
    [InlineData(5, 45, -10, 10, nameof(ClashOpeningDecision.LinkedTaskFit.TooSmall))]
    [InlineData(45, 90, -10, 10, nameof(ClashOpeningDecision.LinkedTaskFit.NotATask))]
    [InlineData(40, 90, -10, 10, nameof(ClashOpeningDecision.LinkedTaskFit.NotATask))]
    [InlineData(0, 45, -5, 5, nameof(ClashOpeningDecision.LinkedTaskFit.Fits))] // shallower than the host
    [InlineData(0, 45, 10, 30, nameof(ClashOpeningDecision.LinkedTaskFit.NotATask))] // only touches a face
    [InlineData(0, 45, 9.999, 30, nameof(ClashOpeningDecision.LinkedTaskFit.NotATask))] // under 1 mm in
    public void LinkedTaskReachesIntoTheHostAndCoversTheClash(double minX, double maxX, double minZ, double maxZ, string expected)
    {
        var family = new Box3D(minX, 0, minZ, maxX, 30, maxZ);

        Assert.Equal(expected, ClashOpeningDecision.ClassifyLinkedTask(family, Required, (-10, 10)).ToString());
    }

    // The host faces are at Z -10 and 10.
    [Theory]
    [InlineData(-5, 5, true)] // thinner than the host
    [InlineData(-10, 500, true)] // through, far out on one side
    [InlineData(-2, 14, true)] // shifted, middle still inside
    [InlineData(8, 500, false)] // a slab task poking into a wall
    [InlineData(-10 + (2 / 304.8), 500, true)] // 2 mm short of a face still goes through
    [InlineData(-10 + (3 / 304.8), 500, false)]
    public void NeighbourTaskBelongsToTheHostThroughItOrWithItsMiddleInside(double minZ, double maxZ, bool belongs) =>
        Assert.Equal(belongs, ClashOpeningDecision.IsHostsTask(new Box3D(0, 0, minZ, 1, 1, maxZ), (-10, 10)));

    // The task spans X and Y 0..100; the host faces are at Z -10 and 10.
    [Theory]
    [InlineData(10, -10, 5, true)] // ends inside the host
    [InlineData(10, -500, -5, true)] // reaches in from outside
    [InlineData(120, -10, 5, false)] // beside the task
    [InlineData(10, 20, 30, false)] // nothing between the host faces
    public void BodyStandsInATaskItCrossesBetweenTheHostFaces(double minX, double minZ, double maxZ, bool stands) =>
        Assert.Equal(stands, ClashOpeningDecision.StandsInTask(new Box3D(minX, 10, minZ, minX + 5, 15, maxZ),
            [new Box3D(0, 0, -5, 100, 100, 5)], (-10, 10), 0.001));

    // The task spans X and Y 0..100.
    [Theory]
    [InlineData(-50, 200, 200, -50, true)] // slants across it
    [InlineData(-50, 260, 260, -50, false)] // passes its corner, though the boxes overlap
    [InlineData(50, -10, 50, 200, true)] // along an axis
    [InlineData(-200, 350, -50, 200, false)] // its line would cross it, but the run ends short
    public void SlantedRunCrossesATaskOnlyWithItsLine(double fromX, double fromY, double toX, double toY, bool crosses) =>
        Assert.Equal(crosses, ClashOpeningDecision.SegmentCrosses(new Box3D(0, 0, -5, 100, 100, 5), (fromX, fromY), (toX, toY)));

    [Theory]
    [InlineData(-50, 50, -10, 150, 50, 10, true)] // slanted run crosses XY and Z inside the slab
    [InlineData(-50, 50, 30, 250, 50, 0, false)] // crosses XY while above the slab; enters Z past the opening
    [InlineData(-50, 50, 5, 150, 50, 5, true)] // horizontal run lying on the top face (Z == MaxZ)
    [InlineData(-50, 50, 6, 150, 50, 6, false)] // horizontal run passing above the slab
    [InlineData(50, 50, 0, 50, 50, 0, false)] // zero-length segment
    public void SegmentCrosses3DChecksDepthWithInclusiveZFaces(double fromX, double fromY, double fromZ, double toX, double toY, double toZ, bool crosses)
    {
        var box = new Box3D(0, 0, -5, 100, 100, 5);
        Assert.Equal(crosses, ClashOpeningDecision.SegmentCrosses(box, (fromX, fromY, fromZ), (toX, toY, toZ)));
    }

    // A riser turned in plan, in mm, with 50 clearance and a 10 step: the opening is that of its section, not of the box
    // around it in the project axes. The connector may give the direction of either side.
    [Theory]
    [InlineData(400, 200, 0, 500, 300)]
    [InlineData(400, 200, 30, 500, 300)]
    [InlineData(400, 200, 45, 500, 300)]
    [InlineData(400, 200, 60, 500, 300)]
    [InlineData(400, 200, 90, 500, 300)]
    [InlineData(400, 200, 200, 500, 300)]
    [InlineData(1100, 300, 45, 1200, 400)] // in the project axes: 1090 × 1090, refused by its diagonal
    public void TurnedRiserGetsTheOpeningOfItsSection(double width, double height, double degrees, double longSide, double shortSide)
    {
        (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
        (double X, double Y)[] corners =
        [
            .. from along in new[] { -width / 2, width / 2 }
               from across in new[] { -height / 2, height / 2 }
               select ((along * cos) - (across * sin), (along * sin) + (across * cos)),
        ];
        foreach ((double sideX, double sideY) in new[] { (cos, sin), (-sin, cos) })
        {
            (double x, double y) = ClashOpeningDecision.SideNearestX(sideX, sideY);
            Box3D body = Box3D.FromPoints([.. corners.Select(corner => ((corner.X * x) + (corner.Y * y), (corner.Y * x) - (corner.X * y), 0.0))]);
            Box3D sized = ClashOpeningSizing.Size(ClashOpeningSizing.ExpandWithClearance(body, 50, 0, 200), 0, 10, 0, false);

            Assert.True(x >= Math.Abs(y) - 1e-9, $"the frame turned more than 45°: {x}, {y}");
            Assert.Equal(longSide, Math.Max(sized.MaxX - sized.MinX, sized.MaxY - sized.MinY), 6);
            Assert.Equal(shortSide, Math.Min(sized.MaxX - sized.MinX, sized.MaxY - sized.MinY), 6);
        }
    }

    // Existing tasks and openings of a square riser were made along the project axes and must still be read.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void RiserStandingSquareKeepsTheProjectAxes(double x, double y) =>
        Assert.Equal((1d, 0d), ClashOpeningDecision.SideNearestX(x, y));

    [Fact]
    public void EveryServiceTakesTheSmallestLinkedTaskThatCoversIt()
    {
        var first = new Box3D(0, 0, -10, 10, 10, 10);
        var second = new Box3D(100, 0, -10, 110, 10, 10);
        (string, Box3D) casing = ("casing", new Box3D(-50, -50, -10, 50, 50, 10));
        (string, Box3D) task = ("task", first);

        int searches = 0;
        var firstCleared = first with { MinX = -10 };
        var cleared = second with { MaxX = 120 };
        var (match, needed) = ClashOpeningDecision.Fit<string>(
            [new(first, firstCleared, null), new(second, cleared, null)],
            () =>
            {
                searches++;
                return [casing, task];
            }, (-10, 10), sizedByTasks: true);

        Assert.Equal(1, searches);
        Assert.Equal(ClashOpeningDecision.BlendTaskWithClearance(first, firstCleared).Union(cleared), needed);
        Assert.Equal(1, match.Covered);
        Assert.Equal("task", Assert.Single(match.Tasks).Element);
        Assert.Null(match.TooSmall);
    }

    // The host faces are at Z -10 and 10; the first task is X 0..60.
    [Theory]
    [InlineData(10, 40, -2.5, 62.5)] // service inside the task blends halfway without triggering the wider neighbour
    [InlineData(100, 140, -2.5, 145)] // service outside keeps its full clearance
    public void ServiceInsideAClashingTaskBlendsHalfway(double minX, double maxX, double neededMin, double neededMax)
    {
        ClashOpeningDecision.Taken<string> task = new(new Box3D(0, 0, -12, 60, 30, 12), new Box3D(0, 0, -10, 60, 30, 10), "task");
        ClashOpeningDecision.Taken<string> inside = new(new Box3D(5, 5, -10, 55, 25, 10), new Box3D(-5, 0, -10, 65, 30, 10), null);
        ClashOpeningDecision.Taken<string> other = new(new Box3D(minX, 5, -10, maxX, 25, 10), new Box3D(minX - 5, 0, -10, maxX + 5, 30, 10), null);
        (string, Box3D) neighbour = ("neighbour", new Box3D(5, 0, -10, 70, 30, 10));

        Box3D needed = ClashOpeningDecision.Fit([task, inside, other], () => [neighbour], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(neededMin, 0, -10, neededMax, 30, 10), needed);
    }

    [Theory]
    [InlineData(80, 220, 65, 235)] // tighter task (140) vs cleared (200) -> midpoint (170)
    [InlineData(0, 300, 0, 300)] // larger task (300) vs cleared (200) -> max (300)
    [InlineData(0, 220, 0, 235)] // asymmetric task -> max on wider side, midpoint on tighter side
    public void ServiceBlendsWithSmallerTaskAndExpandsToLargerTask(double taskMinX, double taskMaxX, double expectedMinX, double expectedMaxX)
    {
        var pipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 200, 200, 10),
            new Box3D(50, 50, -10, 250, 250, 10),
            null);
        (string, Box3D) task = ("task", new Box3D(taskMinX, 0, -12, taskMaxX, 300, 12));

        Box3D needed = ClashOpeningDecision.Fit([pipe], () => [task], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(expectedMinX, 0, -10, expectedMaxX, 300, 10), needed);
    }

    [Theory]
    [InlineData(80, 220, 65, 235)]
    [InlineData(0, 300, 0, 300)]
    public void TaskAndServiceProduceSameBoundsRegardlessOfOrder(double taskMinX, double taskMaxX, double expectedMinX, double expectedMaxX)
    {
        var taskBox = new Box3D(taskMinX, 80, -12, taskMaxX, 220, 12);
        var task = new ClashOpeningDecision.Taken<string>(taskBox, taskBox with { MinZ = -10, MaxZ = 10 }, "task");
        var pipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 200, 200, 10),
            new Box3D(50, 50, -10, 250, 250, 10),
            null);

        Box3D taskFirst = ClashOpeningDecision.Fit([task, pipe], () => [], (-10, 10), sizedByTasks: true).Needed;
        Box3D pipeFirst = ClashOpeningDecision.Fit([pipe], () => [("task", taskBox)], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(expectedMinX, 65, -10, expectedMaxX, 235, 10), taskFirst);
        Assert.Equal(taskFirst, pipeFirst);
    }

    [Fact]
    public void FitThrowsWhenBodiesEmpty() =>
        Assert.Throws<ArgumentException>(() => ClashOpeningDecision.Fit<string>([], () => [], (-10, 10), sizedByTasks: true));

    [Fact]
    public void MultipleTooSmallTasksAreAllIncludedRegardlessOfOrder()
    {
        var pipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 200, 200, 10),
            new Box3D(50, 50, -10, 250, 250, 10),
            null);
        (string, Box3D) smallA = ("a", new Box3D(0, 80, -12, 160, 220, 12));
        (string, Box3D) smallB = ("b", new Box3D(140, 20, -12, 300, 180, 12));

        Box3D ab = ClashOpeningDecision.Fit([pipe], () => [smallA, smallB], (-10, 10), sizedByTasks: true).Needed;
        Box3D ba = ClashOpeningDecision.Fit([pipe], () => [smallB, smallA], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(0, 20, -10, 300, 250, 10), ab);
        Assert.Equal(ab, ba);
    }

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), 300, 350, true)] // cleared box (250..400) within 150 mm of task (0..100)
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), 301, 351, false)] // gap 151 mm > 150 mm
    [InlineData(nameof(ClashOpeningServiceKind.Tray), 90, 150, true)] // body overlaps task
    [InlineData(nameof(ClashOpeningServiceKind.Tray), 110, 160, false)] // body outside task, even though cleared box reaches
    public void IsInTaskReachUsesMergeGapForServicesAndOverlapOnlyForTrays(string kindName, double minX, double maxX, bool expected)
    {
        var kind = Enum.Parse<ClashOpeningServiceKind>(kindName);
        var task = new Box3D(0, 0, -12, 100, 100, 12);
        var body = new Box3D(minX, 20, -10, maxX, 80, 10);
        var cleared = new Box3D(minX - 50, -30, -10, maxX + 50, 130, 10);

        Assert.Equal(expected, ClashOpeningDecision.IsInTaskReach(kind, body, cleared, task, mergeGap: 150));
    }

    [Fact]
    public void MixedZoneProducesSameBoundsRegardlessOfOrder()
    {
        var taskBox = new Box3D(80, 80, -12, 220, 220, 12);
        var task = new ClashOpeningDecision.Taken<string>(taskBox, taskBox with { MinZ = -10, MaxZ = 10 }, "task");
        var covered = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 180, 180, 10),
            new Box3D(50, 50, -10, 230, 230, 10),
            null);
        var protruding = new ClashOpeningDecision.Taken<string>(
            new Box3D(120, 100, -10, 260, 180, 10),
            new Box3D(70, 50, -10, 310, 230, 10),
            null);
        var beside = new ClashOpeningDecision.Taken<string>(
            new Box3D(250, 90, -10, 320, 160, 10),
            new Box3D(200, 40, -10, 370, 210, 10),
            null);

        Box3D expected = new(65, 40, -10, 370, 230, 10);
        Assert.Equal(expected, ClashOpeningDecision.Fit([task, covered, protruding, beside], () => [], (-10, 10), sizedByTasks: true).Needed);
        Assert.Equal(expected, ClashOpeningDecision.Fit([beside, protruding, covered, task], () => [], (-10, 10), sizedByTasks: true).Needed);
        Assert.Equal(expected, ClashOpeningDecision.Fit([covered, beside, task, protruding], () => [], (-10, 10), sizedByTasks: true).Needed);
    }

    [Theory]
    [InlineData(80, 220, 65, 235)] // tighter task (140) vs cleared (200) -> midpoint (170)
    [InlineData(0, 300, 0, 300)] // larger task (300) vs cleared (200) -> never shrinks below task (300)
    [InlineData(0, 220, 0, 235)] // asymmetric task -> midpoint per side, clamped to task
    [InlineData(50, 250, 50, 250)] // equal bounds
    public void BlendTaskWithClearanceTakesMidpointWithoutShrinkingTask(double taskMinX, double taskMaxX, double expectedMinX, double expectedMaxX)
    {
        var task = new Box3D(taskMinX, 20, -12, taskMaxX, 280, 12);
        var cleared = new Box3D(50, 50, -10, 250, 250, 10);

        Box3D blended = ClashOpeningDecision.BlendTaskWithClearance(task, cleared);

        Assert.Equal(new Box3D(expectedMinX, 20, -10, expectedMaxX, 280, 10), blended);
    }

    [Fact]
    public void TaskClashAloneUsesTaskSize()
    {
        var task = new ClashOpeningDecision.Taken<string>(
            new Box3D(80, 80, -12, 220, 220, 12),
            new Box3D(80, 80, -10, 220, 220, 10),
            "task");

        Box3D needed = ClashOpeningDecision.Fit([task], () => [], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(80, 80, -10, 220, 220, 10), needed);
    }

    [Fact]
    public void TaskClashWithMultipleCoClashingServicesTakesUnionOfBlends()
    {
        var task = new ClashOpeningDecision.Taken<string>(
            new Box3D(80, 80, -12, 220, 220, 12),
            new Box3D(80, 80, -10, 220, 220, 10),
            "task");
        var leftPipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 150, 150, 10),
            new Box3D(50, 50, -10, 200, 200, 10),
            null);
        var rightPipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(150, 150, -10, 210, 210, 10),
            new Box3D(100, 100, -10, 260, 260, 10),
            null);

        Box3D needed = ClashOpeningDecision.Fit([task, leftPipe, rightPipe], () => [], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(65, 65, -10, 240, 240, 10), needed);
    }

    [Theory]
    [InlineData(100, 240, 50, 290)] // protruding right: full clearance + full task height
    [InlineData(100, 300, 50, 350)] // far-protruding right: full clearance + full task
    [InlineData(60, 240, 10, 290)] // wider on both sides: full clearance + full task
    [InlineData(250, 350, 80, 400)] // beside task (outside it): union of task and full clearance
    public void ServiceExtendingBeyondOrBesideTaskKeepsFullClearanceAndIncludesTask(double minX, double maxX, double expectedMinX, double expectedMaxX)
    {
        var task = new ClashOpeningDecision.Taken<string>(
            new Box3D(80, 0, -12, 220, 300, 12),
            new Box3D(80, 0, -10, 220, 300, 10),
            "task");
        var service = new ClashOpeningDecision.Taken<string>(
            new Box3D(minX, 100, -10, maxX, 200, 10),
            new Box3D(minX - 50, 50, -10, maxX + 50, 250, 10),
            null);

        Box3D needed = ClashOpeningDecision.Fit([task, service], () => [], (-10, 10), sizedByTasks: true).Needed;

        Assert.Equal(new Box3D(expectedMinX, 0, -10, expectedMaxX, 300, 10), needed);
    }

    [Fact]
    public void MepClashProtrudingPastNearbyTaskKeepsFullClearanceAndIncludesTask()
    {
        var pipe = new ClashOpeningDecision.Taken<string>(
            new Box3D(100, 100, -10, 240, 200, 10),
            new Box3D(50, 50, -10, 290, 250, 10),
            null);
        (string, Box3D) nearbyTask = ("task", new Box3D(80, 0, -12, 220, 300, 12));

        var (openingMatch, openingNeeded) = ClashOpeningDecision.Fit([pipe], () => [nearbyTask], (-10, 10), sizedByTasks: true);
        Assert.Equal(0, openingMatch.Covered);
        Assert.Equal("task", openingMatch.TooSmall?.Element);
        Assert.Equal(new Box3D(50, 0, -10, 290, 300, 10), openingNeeded);

        var (taskMatch, taskNeeded) = ClashOpeningDecision.Fit([pipe], () => [nearbyTask], (-10, 10), sizedByTasks: false);
        Assert.Equal(0, taskMatch.Covered);
        Assert.Equal("task", taskMatch.TooSmall?.Element);
        Assert.Equal(new Box3D(50, 50, -10, 290, 250, 10), taskNeeded);
    }

    [Theory]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), 40, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Duct), 40, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Equipment), 40, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Task), 40, true)]
    [InlineData(nameof(ClashOpeningServiceKind.Tray), 40, false)]
    [InlineData(nameof(ClashOpeningServiceKind.Pipe), 200, false)]
    public void OwnOpeningRecheckSkipsTraysAndBodiesOutside(string kindName, double centerX, bool expected)
    {
        var kind = Enum.Parse<ClashOpeningServiceKind>(kindName);
        var body = new Box3D(centerX - 10, 40, -10, centerX + 10, 60, 10);
        Box3D[] ownOpenings = [new Box3D(0, 0, -10, 100, 100, 10)];

        Assert.Equal(expected, ClashOpeningDecision.ShouldRecheckThroughOwnOpening(kind, body, ownOpenings));
        Assert.False(ClashOpeningDecision.ShouldRecheckThroughOwnOpening(kind, body, ownOpenings: null));
    }

    [Fact]
    public void WithoutSizingByTasksEveryClearanceStays()
    {
        ClashOpeningDecision.Taken<string> pipe = new(new Box3D(5, 5, -10, 40, 25, 10), Required, null);
        (string, Box3D) task = ("task", new Box3D(0, 0, -10, 90, 90, 10));

        (ClashOpeningDecision.LinkedMatch<string> tasks, Box3D needed) =
            ClashOpeningDecision.Fit([pipe], () => [task], (-10, 10), sizedByTasks: false);

        Assert.Equal(1, tasks.Covered);
        Assert.Equal(Required, needed);
    }

    [Theory]
    [InlineData(1, 1, false, false, false, nameof(ClashOpeningDecision.LinkedRole.Stands))]
    [InlineData(1, 2, false, false, false, nameof(ClashOpeningDecision.LinkedRole.Blocks))]
    [InlineData(0, 1, true, false, false, nameof(ClashOpeningDecision.LinkedRole.Blocks))]
    [InlineData(1, 1, false, false, true, nameof(ClashOpeningDecision.LinkedRole.None))]
    [InlineData(0, 1, false, false, false, nameof(ClashOpeningDecision.LinkedRole.None))]
    [InlineData(1, 2, false, true, true, nameof(ClashOpeningDecision.LinkedRole.SizesCut))]
    [InlineData(0, 1, true, true, false, nameof(ClashOpeningDecision.LinkedRole.None))]
    [InlineData(0, 1, true, true, true, nameof(ClashOpeningDecision.LinkedRole.None))]
    public void LinkedTasksTakeOneRole(int covered, int bodies, bool tooSmall, bool cutsOpening, bool hasOwn, string expected)
    {
        Assert.Equal(expected, ClashOpeningDecision.RoleOfLinked(covered, bodies, tooSmall, cutsOpening, hasOwn).ToString());
    }

    [Theory]
    [InlineData(10, 9, true, nameof(CutResult.Verified))]
    [InlineData(10, 9, false, nameof(CutResult.Verified))]
    [InlineData(10, 10, true, nameof(CutResult.RetryNative))]
    [InlineData(10, 10, false, nameof(CutResult.Reject))]
    [InlineData(10, 11, false, nameof(CutResult.Reject))]
    [InlineData(10, 9.9999999999, true, nameof(CutResult.RetryNative))]
    [InlineData(10, 0, true, nameof(CutResult.RetryNative))]
    [InlineData(10, 0, false, nameof(CutResult.Reject))]
    [InlineData(0, 0, false, nameof(CutResult.Reject))]
    [InlineData(1, double.NaN, false, nameof(CutResult.Reject))]
    [InlineData(1, double.PositiveInfinity, true, nameof(CutResult.RetryNative))]
    [InlineData(1, -1, true, nameof(CutResult.RetryNative))]
    [InlineData(double.NaN, 1, false, nameof(CutResult.Reject))]
    [InlineData(double.PositiveInfinity, 1, false, nameof(CutResult.Reject))]
    public void NewCutRequiresMeasurableVolumeLoss(double before, double after, bool usingFamily, string expected)
    {
        Assert.Equal(expected, ClashOpeningDecision.CheckNewCut(before, after, 1e-9, usingFamily).ToString());
    }

    [Fact]
    public void ClashWithoutTaskOrOpeningIsServedFromScratch()
    {
        var resolution = PlanWall();

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Create, Required, Sized), resolution);
    }

    [Fact]
    public void MergingWithADeeperTaskKeepsItsDepth()
    {
        // The task also passes a wall this clash does not see; the merge must not pull it back to this host.
        Box3D deeper = new(40, 0, -30, 90, 30, 30);

        var resolution = PlanWall(deeper);

        Assert.Equal(ClashOpeningActionKind.Merge, resolution.Action);
        Assert.Equal(-30, resolution.EffectiveRequired.MinZ);
        Assert.Equal(30, resolution.EffectiveRequired.MaxZ);
    }

    [Fact]
    public void NeighboursTaskThatCoversTheClashIsTakenAsItIs()
    {
        // Larger than needed: it is not ClashWorks' own for this clash, so it is left alone.
        Box3D larger = new(-52.5, -60, -10, 97.5, 90, 10);

        var resolution = PlanWall(larger);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, larger, larger), resolution);
    }

    [Fact]
    public void ClashWorksTaskOfThisClashAloneIsCurrentOnlyWhenItMatchesTheSizedBox()
    {
        Box3D larger = new(-52.5, -60, -10, 97.5, 90, 10);

        var exact = PlanWall(Sized, tagged: true, needed: Required);
        var tooLarge = PlanWall(larger, tagged: true, needed: Required);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, Required, Sized), exact);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), tooLarge);
    }

    [Fact]
    public void ClashWorksTaskOfThisClashAloneThatIsTooSmallIsGrown()
    {
        Box3D tooSmall = new(-2.5, 0, -10, 47.5, 30, 10);

        var resolution = PlanWall(tooSmall, tagged: true, needed: Required);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), resolution);
    }

    [Fact]
    public void TaskOfUnknownUseKeepsWhatItAlreadyOpens()
    {
        Box3D larger = new(-52.5, -60, -10, 97.5, 90, 10);

        var resolution = PlanWall(larger, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, larger, larger), resolution);
    }

    [Fact]
    public void NeighbourThatOnlyLacksTheChosenTypeOrLevelIsCorrectedInPlace()
    {
        var resolution = PlanWall(Sized, needsCorrection: true);

        Assert.Equal(ClashOpeningActionKind.Update, resolution.Action);
        Assert.Equal(Sized, resolution.Sized);
    }

    [Fact]
    public void NeighbourThatMissesPartOfTheClashIsMergedWithTheUnionOfBoth()
    {
        Box3D beside = new(-52.5, -10, -10, 20, 40, 10);

        var resolution = PlanWall(beside);

        // The neighbour reaches only 20 along the wall while the clash needs 45: both together, rounded to 100 mm.
        Box3D union = new(-52.5, -10, -10, 45, 40, 10);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Merge, union, new Box3D(-53.75, -10, -10, 46.25, 40, 10)), resolution);
    }

    [Fact]
    public void CoveringCandidateBeatsCloserNeighbourAndTakesItIn()
    {
        var closer = new ClashOpeningDecision.Candidate<string>("closer", new Box3D(5, 0, -10, 40, 30, 10));
        var covering = new ClashOpeningDecision.Candidate<string>("covering", new Box3D(-10, -10, -10, 90, 40, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [closer, covering], candidate => candidate?.Element == "covering");

        Assert.Same(covering, plan.Match);
        Assert.Same(closer, Assert.Single(plan.Absorbed));
        Assert.Equal(ClashOpeningActionKind.Merge, plan.Resolution.Action);
        Assert.Equal(covering.Box!.Value, plan.Resolution.EffectiveRequired);
    }

    [Fact]
    public void TaggedCandidateWinsEvenWithoutAReadableBox()
    {
        var covering = new ClashOpeningDecision.Candidate<string>("covering", Sized);
        var tagged = new ClashOpeningDecision.Candidate<string>("tagged", null, TaggedForClash: true);

        var plan = ClashOpeningDecision.Plan(WallRequirements, [covering, tagged], _ => false);

        Assert.Same(tagged, plan.Match);
        // The other one is taken in, so the tagged one has to open what it opened.
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Sized, Sized), plan.Resolution);
    }

    [Fact]
    public void SmallNeighbourInsideTheCoveringTaskIsAbsorbed()
    {
        var covering = new ClashOpeningDecision.Candidate<string>("covering", Sized);
        var small = new ClashOpeningDecision.Candidate<string>("small", new Box3D(10, 0, -10, 20, 20, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [covering, small], _ => false);

        Assert.Equal(small, Assert.Single(plan.Absorbed));
        Assert.Equal(ClashOpeningActionKind.Merge, plan.Resolution.Action);
    }

    [Fact]
    public void AbsorptionFollowsTheChainAndStopsAtTheGap()
    {
        var far = new ClashOpeningDecision.Candidate<string>("far", new Box3D(500, 0, -10, 520, 30, 10));
        var second = new ClashOpeningDecision.Candidate<string>("second", new Box3D(140, 0, -10, 160, 30, 10));
        var first = new ClashOpeningDecision.Candidate<string>("first", new Box3D(80, 0, -10, 100, 30, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [far, second, first], _ => false);

        Assert.Same(first, plan.Match);
        Assert.Equal(second, Assert.Single(plan.Absorbed));
        Assert.Equal(160, plan.Resolution.EffectiveRequired.MaxX);
    }

    [Fact]
    public void TaggedTaskAbsorbsItsNeighbourAndStaysAnUpdate()
    {
        var tagged = new ClashOpeningDecision.Candidate<string>("tagged", Sized, TaggedForClash: true);
        var near = new ClashOpeningDecision.Candidate<string>("near", new Box3D(60, 0, -10, 80, 30, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [tagged, near], _ => false);

        Assert.Equal(near, Assert.Single(plan.Absorbed));
        Assert.Equal(ClashOpeningActionKind.Update, plan.Resolution.Action);
        Assert.Equal(80, plan.Resolution.EffectiveRequired.MaxX);
    }

    [Fact]
    public void NeighbourThatIsNotOursIsLeftStanding()
    {
        var covering = new ClashOpeningDecision.Candidate<string>("covering", Sized);
        var manual = new ClashOpeningDecision.Candidate<string>("manual", new Box3D(10, 0, -10, 20, 20, 10), Absorbable: false);

        var plan = ClashOpeningDecision.Plan(WallRequirements, [covering, manual], _ => false);

        Assert.Empty(plan.Absorbed);
    }

    // Merging replaces what it merges with, and a covering one with neighbours is redrawn: neither may happen to it.
    [Fact]
    public void OpeningThatIsNotOursIsNeverReplaced()
    {
        var partial = new ClashOpeningDecision.Candidate<string>("manual", new Box3D(60, 0, -10, 80, 30, 10), Absorbable: false);
        var covering = new ClashOpeningDecision.Candidate<string>("manual", Sized, Absorbable: false);
        var near = new ClashOpeningDecision.Candidate<string>("near", new Box3D(60, 0, -10, 80, 30, 10));

        Assert.Null(ClashOpeningDecision.Plan(WallRequirements, [partial], _ => false).Match);
        var kept = ClashOpeningDecision.Plan(WallRequirements, [covering, near], _ => false);
        Assert.Equal(ClashOpeningActionKind.AlreadyCurrent, kept.Resolution.Action);
        Assert.Empty(kept.Absorbed);
    }

    // The opening was cut 350 wide and high; the clash needs 50 today, so every side is off by the 150 still corrected.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedOpeningIsCutBackToWhatItsServicesNeed(bool sharedWithThisClash)
    {
        var oversized = new ClashOpeningDecision.Candidate<string>("old", new Box3D(-152.5, -160, -10, 197.5, 190, 10),
            TaggedForClash: sharedWithThisClash, Needed: Required);

        var plan = ClashOpeningDecision.Plan(WallRequirements, [oversized], _ => false);

        Assert.Same(oversized, plan.Match);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), plan.Resolution);
    }

    // Another service runs through the opening at 60..80; the one the clash is about needs 0..45.
    [Fact]
    public void OpeningIsNotCutBackOverAnotherServiceInIt()
    {
        var inUse = new Box3D(0, 0, -10, 80, 30, 10);

        var resolution = PlanWall(new Box3D(-50, -60, -10, 100, 90, 10), tagged: true, needed: inUse);

        Assert.Equal(ClashOpeningActionKind.Update, resolution.Action);
        Assert.Equal(inUse, resolution.EffectiveRequired);
        Assert.True(ClashOpeningSizing.Covers(resolution.Sized, inUse));
    }

    // One side past the limit is enough, even when the whole width or height is not 300 larger.
    [Theory]
    [InlineData(151, 0, 0, 0)]
    [InlineData(0, 151, 0, 0)]
    [InlineData(0, 0, 151, 0)]
    [InlineData(0, 0, 0, 151)]
    public void OpeningLargerByMoreThanTheLimitIsLeftAlone(double left, double bottom, double right, double top)
    {
        Box3D oversized = new(-2.5 - left, -10 - bottom, -10, 47.5 + right, 40 + top, 10);

        var resolution = PlanWall(oversized, tagged: true, needed: Required);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, oversized, oversized, LeftOversized: true), resolution);
    }

    [Fact]
    public void OpeningWithUnknownNeededAndOffStepSizeStaysAlreadyCurrent()
    {
        var offStep = new Box3D(-3, -3, -10, 52, 42, 10);

        var resolution = PlanWall(offStep, tagged: true, needed: null);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, offStep, offStep), resolution);
    }

    [Fact]
    public void OversizedTaskOfTheWrongTypeIsUpdatedAtItsSize()
    {
        Box3D oversized = new(-202.5, -10, -10, 47.5, 40, 10);

        var resolution = PlanWall(oversized, tagged: true, needsCorrection: true, needed: Required);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, oversized, oversized, LeftOversized: true), resolution);
    }

    // Its services need 70..90 only, but it is larger than that by more than the limit.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedNeighbourIsMergedWhole(bool besideAMatch)
    {
        var oversized = new ClashOpeningDecision.Candidate<string>(
            "old", new Box3D(60, -200, -10, 400, 240, 10), Needed: new Box3D(70, 0, -10, 90, 30, 10));
        var match = new ClashOpeningDecision.Candidate<string>("match", Sized);

        ClashOpeningDecision.Candidate<string>[] candidates = besideAMatch ? [match, oversized] : [oversized];

        var plan = ClashOpeningDecision.Plan(WallRequirements, candidates, _ => false);

        Assert.Equal(ClashOpeningActionKind.Merge, plan.Resolution.Action);
        Assert.True(ClashOpeningSizing.Covers(plan.Resolution.EffectiveRequired, oversized.Box!.Value));
        Assert.True(plan.Resolution.LeftOversized);
    }

    [Fact]
    public void OversizedMatchThatTakesInANeighbourIsStillReported()
    {
        var match = new ClashOpeningDecision.Candidate<string>("match", new Box3D(-202.5, -10, -10, 47.5, 40, 10), TaggedForClash: true, Needed: Required);
        var near = new ClashOpeningDecision.Candidate<string>("near", new Box3D(60, 0, -10, 80, 30, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [match, near], _ => false);

        Assert.Same(near, Assert.Single(plan.Absorbed));
        Assert.Equal(-202.5, plan.Resolution.EffectiveRequired.MinX);
        Assert.True(plan.Resolution.LeftOversized);
    }

    // The service has moved away from its opening: it still has to be opened, however far that is.
    [Fact]
    public void OpeningThatMissesTheClashIsCorrectedWhateverTheDifference()
    {
        var resolution = PlanWall(new Box3D(300, 300, -10, 600, 600, 10), tagged: true, needed: Required);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), resolution);
    }

    [Fact]
    public void RecheckedOpeningOfTheRightSizeIsCurrent()
    {
        var right = new ClashOpeningDecision.Candidate<string>("right", Sized, Needed: Required);

        var plan = ClashOpeningDecision.Plan(WallRequirements, [right], _ => false);

        Assert.Equal(ClashOpeningActionKind.AlreadyCurrent, plan.Resolution.Action);
    }

    [Fact]
    public void AbsorbedNeighbourBringsOnlyWhatItsServicesNeed()
    {
        var match = new ClashOpeningDecision.Candidate<string>("match", Sized);
        var oversized = new ClashOpeningDecision.Candidate<string>(
            "old", new Box3D(60, -60, -10, 200, 140, 10), Needed: new Box3D(70, 0, -10, 90, 30, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [match, oversized], _ => false);

        Assert.Same(oversized, Assert.Single(plan.Absorbed));
        Assert.Equal(new Box3D(-2.5, -10, -10, 90, 40, 10), plan.Resolution.EffectiveRequired);
    }

    // The opening spans 0..100 in its plane; the host faces are at Z -10 and 10. The third one has moved, but not all the way out.
    [Theory]
    [InlineData(40, 60, -10, 10, true, true)]
    [InlineData(100, 130, -10, 10, false, false)]
    [InlineData(90, 130, -10, 10, false, true)]
    [InlineData(40, 60, 20, 40, false, false)]
    public void ServiceStandsInTheOpeningItRunsThrough(double minX, double maxX, double minZ, double maxZ, bool stands, bool reaches)
    {
        var body = new Box3D(minX, 40, minZ, maxX, 60, maxZ);
        var opening = new Box3D(0, 0, -10, 100, 100, 10);

        Assert.Equal(stands, ClashOpeningDecision.StandsIn(body, opening));
        Assert.Equal(reaches, ClashOpeningSizing.Overlaps(body, opening));
    }

    // The host spans 0..1000 along the wall and 0..300 up; the next wall in line starts at 1000.
    [Theory]
    [InlineData(100, 200, true)]
    [InlineData(1050, 100, false)]
    [InlineData(100, 350, false)]
    public void TaskBelongsToTheHostItsCentreIsOn(double minX, double minY, bool expected) =>
        Assert.Equal(expected, ClashOpeningSizing.IsCentredOn(
            new Box3D(minX, minY, -10, minX + 20, minY + 20, 10), new Box3D(0, 0, -10, 1000, 300, 10)));

    // The host runs from -10 to 10; its own tasks overhang it evenly, a parallel wall's one only reaches in.
    [Theory]
    [InlineData(-110, 110, true)]
    [InlineData(0, 220, false)]
    [InlineData(-220, 0, false)]
    public void TaskBelongsToTheHostItsMiddleIsIn(double minZ, double maxZ, bool expected) =>
        Assert.Equal(expected, ClashOpeningSizing.IsCentredInDepth(new Box3D(0, 0, minZ, 1, 1, maxZ), (-10, 10)));

    private static ClashOpeningDecision.Requirements WallRequirements => new(Required, MergeGap: 150, Wall);

    private static ClashOpeningDecision.Resolution PlanWall(
        Box3D? box = null, bool tagged = false, bool needsCorrection = false, Box3D? needed = null)
    {
        ClashOpeningDecision.Candidate<string>[] candidates = box.HasValue
            ? [new("existing", box, TaggedForClash: tagged, Needed: needed)]
            : [];
        return ClashOpeningDecision.Plan(WallRequirements, candidates, _ => needsCorrection).Resolution;
    }
}

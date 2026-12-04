using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningDecisionTests
{
    // A clash in a 200 mm wall, sized for a task in 50 mm steps.
    private static readonly ClashOpeningDecision.Sizing Wall = new(LevelElevation: 0, SizeStep: 50, ElevationStep: 0, IsWall: true);
    private static readonly Box3D Required = new(0, 0, -10, 45, 30, 10);
    private static readonly Box3D Sized = new(-2.5, -10, -10, 47.5, 40, 10);

    // A lone 100 mm pipe with its clearance through a 200 mm slab; a round task is sized in 10 mm steps.
    private static readonly ClashOpeningDecision.Sizing Slab = new(LevelElevation: 0, SizeStep: 10, ElevationStep: 0, IsWall: false);
    private static readonly Box3D Pipe = new(-50, -50, 0, 50, 50, 200);
    private static readonly Box3D PipeCircle = new(-50, -50, 0, 50, 50, 200);
    private static readonly ClashOpeningPipeDrift Straight = new(0, 0, 1);

    [Fact]
    public void ClashWithoutTaskOrOpeningIsServedFromScratch()
    {
        var resolution = PlanWall();

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Create, Required, Sized), resolution);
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

        var exact = PlanWall(Sized, tagged: true);
        var tooLarge = PlanWall(larger, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, Required, Sized), exact);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), tooLarge);
    }

    [Fact]
    public void ClashWorksTaskOfThisClashAloneThatIsTooSmallIsGrown()
    {
        Box3D tooSmall = new(-2.5, 0, -10, 47.5, 30, 10);

        var resolution = PlanWall(tooSmall, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), resolution);
    }

    [Fact]
    public void TaskSharedWithOtherClashesKeepsWhatItAlreadyOpens()
    {
        Box3D larger = new(-52.5, -60, -10, 97.5, 90, 10);

        var resolution = PlanWall(larger, tagged: true, hasOtherPairs: true);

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
    public void NeighboursRoundTaskTooSmallForThePipeGrowsAroundItsOwnCentre()
    {
        Box3D existing = new(-40, -40, 0, 40, 40, 150);

        var resolution = PlanRound(existing);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Merge, Pipe, PipeCircle), resolution);
    }

    [Fact]
    public void RoundTaskOffThePipeAxisGrowsByTheOffsetAndKeepsItsCentre()
    {
        // Centre at (30, 0): the pipe needs 30 + 50 from there.
        Box3D existing = new(-10, -40, 0, 70, 40, 200);

        var resolution = PlanRound(existing);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Merge, Pipe, new Box3D(-50, -80, 0, 110, 80, 200)), resolution);
    }

    [Fact]
    public void ClashWorksRoundTaskOfThisClashAloneIsMovedOntoThePipe()
    {
        Box3D existing = new(-10, -40, 0, 70, 40, 150);

        var resolution = PlanRound(existing, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, PipeCircle), resolution);
    }

    [Fact]
    public void ClashWorksRoundTaskSharedWithOtherClashesKeepsItsCentreAndItsDepth()
    {
        Box3D existing = new(-10, -40, 0, 70, 40, 250);

        var resolution = PlanRound(existing, tagged: true, hasOtherPairs: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, new Box3D(-50, -80, 0, 110, 80, 250)), resolution);
    }

    [Fact]
    public void CoveringRoundTaskIsCurrentUnlessItIsClashWorksOwnForThisClashAlone()
    {
        Box3D covering = new(-60, -60, -20, 60, 60, 220);

        var neighbour = PlanRound(covering);
        var own = PlanRound(covering, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.AlreadyCurrent, Pipe, covering), neighbour);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, PipeCircle), own);
    }

    [Fact]
    public void CoveringRoundTaskWhoseChosenTypeDiffersIsCorrectedInPlace()
    {
        Box3D covering = new(-60, -60, -20, 60, 60, 220);

        var resolution = PlanRound(covering, needsCorrection: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, covering), resolution);
    }

    [Fact]
    public void ClashWorksRoundTaskThatCannotBeReadIsPlacedAnewOnTheClash()
    {
        var resolution = PlanRound(null, tagged: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, PipeCircle), resolution);
    }

    [Fact]
    public void RoundTaskOnAnotherLevelIsRebasedWithoutShrinking()
    {
        Box3D covering = new(-60, -60, -20, 60, 60, 220);

        var resolution = PlanRound(covering, needsCorrection: true);

        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Pipe, covering), resolution);
    }

    [Fact]
    public void RoundTaskForAnythingButALonePipeNeedsTheWholeRectangle()
    {
        Box3D existing = new(-40, -40, 0, 40, 40, 200);

        var resolution = PlanRound(existing, lonePipe: false);

        // The corner of the pipe's square is 70.7 from the centre: the next 10 mm step is 80.
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Merge, Pipe, new Box3D(-80, -80, 0, 80, 80, 200)), resolution);
    }

    [Fact]
    public void CoveringCandidateBeatsCloserNeighbourAndIsCorrectedInPlaceWhenNeeded()
    {
        var closer = new ClashOpeningDecision.Candidate<string>("closer", new Box3D(5, 0, -10, 40, 30, 10));
        var covering = new ClashOpeningDecision.Candidate<string>("covering", new Box3D(-10, -10, -10, 90, 40, 10));

        var plan = ClashOpeningDecision.Plan(WallRequirements, [closer, covering], candidate => candidate?.Element == "covering");

        Assert.Same(covering, plan.Match);
        Assert.Equal(ClashOpeningActionKind.Update, plan.Resolution.Action);
        Assert.Equal(covering.Box!.Value, plan.Resolution.EffectiveRequired);
    }

    [Fact]
    public void TaggedCandidateWinsEvenWithoutAReadableBox()
    {
        var covering = new ClashOpeningDecision.Candidate<string>("covering", Sized);
        var tagged = new ClashOpeningDecision.Candidate<string>("tagged", null, TaggedForClash: true);

        var plan = ClashOpeningDecision.Plan(WallRequirements, [covering, tagged], _ => false);

        Assert.Same(tagged, plan.Match);
        Assert.Equal(new ClashOpeningDecision.Resolution(ClashOpeningActionKind.Update, Required, Sized), plan.Resolution);
    }

    [Fact]
    public void RoundCandidateIsRankedByItsCircle()
    {
        var circular = new ClashOpeningDecision.Candidate<string>("round", PipeCircle, IsRound: true);
        var rectangular = new ClashOpeningDecision.Candidate<string>("rectangular", new Box3D(-50, -50, 0, 80, 50, 200));
        var requirements = new ClashOpeningDecision.Requirements(Pipe, 0, 200, 10, Drift: null, Slab);

        var plan = ClashOpeningDecision.Plan(requirements, [circular, rectangular], _ => false);

        Assert.Same(rectangular, plan.Match);
        Assert.Equal(ClashOpeningActionKind.AlreadyCurrent, plan.Resolution.Action);
    }

    private static ClashOpeningDecision.Requirements WallRequirements => new(Required, -10, 10, 50, Drift: null, Wall);

    private static ClashOpeningDecision.Resolution PlanWall(
        Box3D? box = null, bool tagged = false, bool hasOtherPairs = false, bool needsCorrection = false)
    {
        ClashOpeningDecision.Candidate<string>[] candidates = box.HasValue
            ? [new("existing", box, TaggedForClash: tagged, HasOtherPairs: hasOtherPairs)]
            : [];
        return ClashOpeningDecision.Plan(WallRequirements, candidates, _ => needsCorrection).Resolution;
    }

    private static ClashOpeningDecision.Resolution PlanRound(
        Box3D? existing, bool tagged = false, bool hasOtherPairs = false, bool needsCorrection = false, bool lonePipe = true)
    {
        var requirements = new ClashOpeningDecision.Requirements(Pipe, 0, 200, 50, lonePipe ? Straight : null, Slab);
        var candidate = new ClashOpeningDecision.Candidate<string>("existing", existing, IsRound: true, TaggedForClash: tagged, HasOtherPairs: hasOtherPairs);
        return ClashOpeningDecision.Plan(requirements, [candidate], _ => needsCorrection).Resolution;
    }
}

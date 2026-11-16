using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutTests
{
    [Fact]
    public void FitPoolIsStaffThenAlongWithinSegmentThenRaisedRows()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.FitLong, AlongDirection.None));
        Assert.Equal(LabelCandidates.CreateDefaultCandidate(label), candidates[0]);
        Assert.False(candidates[0].HasLeader);
        double maxShift = label.Length * 0.5;
        Assert.All(candidates.Where(c => c.Row == 0), c =>
        {
            Assert.Equal(1, c.Side);
            Assert.True(Math.Abs(c.AlongShift) <= maxShift + LabelLayoutConfig.GeometryTolerance);
        });
        Assert.Contains(candidates, c => c.AlongShift < 0 && c.Row == 0);
        Assert.Contains(candidates, c => c.AlongShift > 0 && c.Row == 0);
        Assert.Contains(candidates, c => c.Row == 1 && c.Side == 1);
        Assert.Contains(candidates, c => c.Row == 1 && c.Side == -1);
        int lastLine = candidates.Select((candidate, index) => (candidate, index)).Last(pair => pair.candidate.Row == 0).index;
        Assert.All(candidates.Skip(lastLine + 1), c => Assert.True(c.Row > 0));
    }

    [Fact]
    public void FitSlidesAlongWhenStaffCollidesWithEarlierText()
    {
        LayoutLabel first = Label(0, 0, 0, 10);
        LayoutLabel second = Label(1, 0, 0, 10.5);
        LabelLayoutResult result = Run([first, second]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.CreateDefaultCandidate(first), result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.True(result.Placements[1]!.HasLeader);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(Math.Abs(result.Placements[1]!.AlongShift) > LabelLayoutConfig.GeometryTolerance);
        Assert.False(LabelGeometry.Conflicts(result.Placements[0]!, result.Placements[1]!));
    }

    [Fact]
    public void FitStaysStaffWhenClear()
    {
        LabelLayoutResult result = Run([Label(0, 0, 0, 10)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.CreateDefaultCandidate(Label(0, 0, 0, 10)), result.Placements[0]);
        Assert.False(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void FitPinsStaffWhenAlongFullyBlocked()
    {
        LayoutLabel fit = Label(0, 0, 0, 10);
        var wall = LabelQuad.FromBox(new XyBox(-500, -500, 500, 500));
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([fit], [[wall]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.CreateDefaultCandidate(fit), result.Placements[0]);
        Assert.False(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void FitRisesToRowsWhenLineIsBlocked()
    {
        LayoutLabel fit = Label(0, 0, 0, 10);
        var wall = LabelQuad.FromBox(new XyBox(-10, -0.6, 10, 0.6));
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([fit], [[wall]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.Row > 0);
        Assert.True(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void RowShortStaysOnPreferredSideWhenClear()
    {
        LayoutLabel[] labels = [Short(0, 0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[1]!.Side);
        AssertClear(result);
    }

    [Fact]
    public void LaterShortIsPlacedWhenEarlierIsFullyBlocked()
    {
        LayoutLabel blocked = Label(0, 0, 0, 0.7);
        LayoutLabel free = Label(1, 10000, 0, 0.7);
        var result = LabelBatchLayout.ArrangeLabels(
            [blocked, free],
            [[LabelQuad.FromBox(new XyBox(-500, -500, 500, 500))], []]);
        Assert.Null(result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.True(result.Placements[1]!.HasLeader);
        LabelComponentPlan unresolved = Assert.Single(result.Plans, plan => plan.TextKeys.Contains("c0:0"));
        Assert.Null(Assert.Single(unresolved.Chosen));
        Assert.Equal(LabelRejectReason.ObstacleBlocked, unresolved.RejectReason);
        LabelComponentPlan applied = Assert.Single(result.Plans, plan => plan.TextKeys.Contains("c1:0"));
        Assert.Equal(result.Placements[1], Assert.Single(applied.Chosen));
    }

    private static LayoutLabel Label(int id, double x, double y, double length) =>
        new(id, id, 0, length, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"c{id}");
}

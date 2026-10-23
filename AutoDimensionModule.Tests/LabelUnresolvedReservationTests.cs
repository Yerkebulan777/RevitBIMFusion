using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelUnresolvedReservationTests
{
    [Fact]
    public void UnresolvedShortKeepsItsDefaultFrameOccupiedForFollowingChains()
    {
        var first = new LayoutLabel(0, 0, 0, 0.7, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 1, 1, ChainKey: "first");
        var next = new LayoutLabel(1, 1, 0, 0.7, new LabelPoint(1.5, 0), new LabelPoint(1.5, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 1, 1, ChainKey: "next");
        LabelRole role = LabelClassifier.ClassifyLabels([first])[0];
        LabelQuad[] obstacles = [.. LabelCandidates.BuildCandidates(first, role).Select(candidate => candidate.Frame)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([first, next], [obstacles, obstacles]);

        Assert.Null(result.Placements[0]);
        Assert.Equal(1, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.False(LabelGeometry.Conflicts(LabelCandidates.CreateDefaultCandidate(first), chosen));
        LabelTrace trace = result.Traces![1];
        Assert.Contains(trace.Rejected, rejection => rejection.Blocker == 0);
    }
}

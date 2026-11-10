using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelNeighborColumnTests
{
    // 45|250|50 case: the middle short is pushed toward its left neighbour; they form a column, not one row.
    [Fact]
    public void ShortStacksOverNeighbourMovedTowardIt()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10, 4),
            Label(1, 1, 5.35, 0.7, 2),
            Label(2, 2, 6.05, 0.7, 3),
            Label(3, 3, 6.75, 0.7, 2),
            Label(4, 4, 12.1, 10, 4),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.NotEqual(roles[1].AlongPreference, roles[2].AlongPreference);

        // Everything on the middle label's own side of its segment is blocked (e.g. a crossing text).
        IReadOnlyList<LabelQuad> none = [];
        IReadOnlyList<LabelQuad> blockRight = [new LabelQuad(new LabelPoint(9, 0), new LabelPoint(1, 0), 2.9, 20)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [none, none, blockRight, none, none]);

        LabelCandidate middle = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate left = Assert.IsType<LabelCandidate>(result.Placements[1]);
        string dump = string.Join("; ", result.Placements.Select((p, i) => $"{i}:{roles[i].Kind}/{roles[i].AlongPreference} r{p?.Row} s{p?.Side} a{p?.AlongShift:0.##} rank{result.Traces?[i].Rank}"));
        // The nearer origin (left) takes the lower row; the middle text moves one row up, aligned over it.
        if (!(left.Row == 1 && middle.Row == 2 && middle.AlongShift < 0 && left.Side == middle.Side))
        {
            Assert.Fail(dump);
        }

        Assert.Equal(left.Frame.Center.X, middle.Frame.Center.X, 9);
        Assert.Equal(2, result.Traces![1].SwappedWith);
        LabelLayoutTestKit.AssertClear(result);
    }

    private static LayoutLabel Label(int id, int sequence, double x, double length, int chars) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), chars == 2 ? 2 : 3, 1, ChainKey: "n", CharCount: chars);
}

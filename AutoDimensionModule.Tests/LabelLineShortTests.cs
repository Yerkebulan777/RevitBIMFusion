using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLineShortTests
{
    [Fact]
    public void OnLineUsesFixedAlongStepsOnStaffRow()
    {
        List<LabelCandidate> onLine = OnLine(Build(Short(0, 0)));
        Assert.Equal(LabelLayoutConfig.MaxAlongSteps * 2, onLine.Count);
        Assert.All(onLine, candidate =>
        {
            Assert.Equal(0, candidate.Row);
            Assert.True(candidate.HasLeader);
        });
    }

    [Fact]
    public void ChainEndsShiftOutwardTowardTheirOwnEdge()
    {
        LayoutLabel[] labels = [Short(0, 0, 0), Short(1, 0.7, 1)];
        LabelRole[] roles = LabelClassifier.Classify(labels);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Negative) { GroupPartnerIndex = 1 }, roles[0]);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Positive) { GroupPartnerIndex = 0 }, roles[1]);
        List<LabelCandidate> first = OnLine(LabelCandidates.Build(labels[0], roles[0]));
        List<LabelCandidate> last = OnLine(LabelCandidates.Build(labels[1], roles[1]));
        Assert.NotEmpty(first);
        Assert.NotEmpty(last);
        Assert.All(first, candidate => Assert.True(candidate.AlongShift < 0));
        Assert.All(last, candidate => Assert.True(candidate.AlongShift > 0));
    }

    [Fact]
    public void ChainEndsStayOnTheDimensionLineWhenFree()
    {
        LabelLayoutResult result = Run([Short(0, 0, 0), Short(1, 0.7, 1)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.All(result.Placements, candidate =>
        {
            Assert.Equal(0, candidate!.Row);
            Assert.Equal(1, candidate.Step);
        });
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ChainEndUsesTheFreeLineBeforeAnInsideRoomRow(bool mirrored, bool inGroup)
    {
        LayoutLabel[] chain = EndChain(mirrored, inGroup);
        int endIndex = mirrored ? chain.Length - 1 : 0;
        chain[endIndex] = chain[endIndex] with { StaysInRoom = point => point.Y > 1 };
        LabelRole role = LabelClassifier.Classify(chain)[endIndex];
        LabelCandidate[] pool = [.. LabelCandidates.Build(chain[endIndex], role)];
        LabelCandidate line = pool.First(candidate => candidate.Row == 0);
        LabelCandidate row = pool.First(candidate => candidate.Row > 0 && candidate.OutOfRoom == 0);
        Assert.True(LabelCandidates.ComparePreference(line, row) < 0);

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate end = Assert.IsType<LabelCandidate>(result.Placements[endIndex]);
        Assert.Equal(0, end.Row);
        Assert.Equal(1, end.OutOfRoom);
        Assert.Equal(mirrored, end.AlongShift > 0);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ChainEndUsesRowsOnlyAfterAllLineSlotsAreBlocked(bool mirrored, bool inGroup)
    {
        LayoutLabel[] chain = EndChain(mirrored, inGroup);
        int endIndex = mirrored ? chain.Length - 1 : 0;
        chain[endIndex] = chain[endIndex] with { StaysInRoom = point => point.Y > 1 };
        LabelRole role = LabelClassifier.Classify(chain)[endIndex];
        IReadOnlyList<LabelQuad>[] obstacles = [.. chain.Select(_ => (IReadOnlyList<LabelQuad>)Array.Empty<LabelQuad>())];
        obstacles[endIndex] = [.. LabelCandidates.Build(chain[endIndex], role).Where(candidate => candidate.Row == 0).Select(candidate => candidate.Frame)];

        LabelLayoutResult result = LabelBatchLayout.Run(chain, obstacles);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate end = Assert.IsType<LabelCandidate>(result.Placements[endIndex]);
        Assert.True(end.Row > 0);
        Assert.Equal(0, end.OutOfRoom);
        AssertClear(result);
    }

    // Центр края вне помещения (RoomAlong): помещение его не держит — линия наружу.
    // Помещение то же, что в тесте выше: линия снаружи, ряды внутри — без правила край ушёл бы в ряд.
    [Fact]
    public void ChainEdgeOutsideTheRoomStaysOnTheLineOutward()
    {
        LayoutLabel end = Short(1, 0.7, 1) with { StaysInRoom = point => point.X > 0.7 && point.Y > 1, RoomAlong = AlongDirection.Negative };
        LabelLayoutResult result = Run([Short(0, 0, 0), end]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    [Fact]
    public void BlockedLineUsesRows()
    {
        LayoutLabel label = Short(0, 0);
        XyBox staff = LabelCandidates.Default(label).Box;
        double midX = (staff.MinX + staff.MaxX) * 0.5;
        double midY = (staff.MinY + staff.MaxY) * 0.5;
        // WHY: маленькая дыра в штатной рамке, чтобы короткий не закрепился, но лидеры в рядах не пересекли препятствие.
        var blocked = new List<XyBox>
        {
            new(midX - 0.1, midY - 0.1, midX + 0.1, midY + 0.1),
        };
        foreach (LabelCandidate onLine in OnLine(Build(label)))
        {
            XyBox box = onLine.Box;
            blocked.Add(new XyBox(box.MinX + 0.2, box.MinY + 0.2, box.MaxX - 0.2, box.MaxY - 0.2));
        }

        LabelLayoutResult result = LabelBatchLayout.Run([label], [blocked.ConvertAll(LabelQuad.FromBox)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.Row >= 1);
        Assert.True(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void LoneBetweenLongsFindsASlotWithinMaxAlongSteps()
    {
        // 1230, 50, 800, 450, 250, 250, 2150 мм: «50» зажат длинными текстами.
        double[] lengths = [1230, 50, 800, 450, 250, 250, 2150];
        int[] chars = [4, 2, 3, 3, 3, 3, 4];
        var labels = new List<LayoutLabel>();
        double start = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            var center = new LabelPoint(start + (lengths[i] / 2), 0);
            start += lengths[i];
            labels.Add(new LayoutLabel(i, 0, i, lengths[i], center, center, new LabelPoint(1, 0), new LabelPoint(0, 1), (chars[i] * 160) + 20, 190, CharCount: chars[i]));
        }

        LabelLayoutResult result = Run(labels);
        LabelCandidate lone = result.Placements[1]!;
        Assert.NotNull(lone);
        Assert.InRange(lone.Step, 0, LabelLayoutConfig.MaxAlongSteps);
        Assert.True(lone.HasLeader || lone.Row > 0);
    }

    [Fact]
    public void TraceCountsRejectedSlotsByBlocker()
    {
        LayoutLabel label = Short(0, 0);
        XyBox staff = LabelCandidates.Default(label).Box;
        XyBox wall = new(staff.MinX - 1, staff.MinY - 1, staff.MaxX + 1, staff.MaxY + 1);
        LabelLayoutResult result = LabelBatchLayout.Run([label], [[LabelQuad.FromBox(wall)]]);
        LabelTrace trace = result.Traces![0];
        Assert.True(trace.ByObstacle > 0);
        Assert.NotEmpty(trace.Rejected);
        Assert.All(trace.Rejected, item => Assert.Equal(-1, item.Blocker));
    }

    private static List<LabelCandidate> OnLine(IReadOnlyList<LabelCandidate> candidates) => [.. candidates.Where(candidate => candidate.Row == 0)];

    private static IReadOnlyList<LabelCandidate> Build(LayoutLabel label) => LabelCandidates.Build(label, LabelClassifier.Classify([label])[0]);

    private static LayoutLabel[] EndChain(bool mirrored, bool inGroup)
    {
        LayoutLabel fit = Short(2, 10, inGroup ? 2 : 1) with { Length = 10 };
        LayoutLabel[] chain = inGroup ? [Short(0, 0, 0), Short(1, 0.7, 1), fit] : [Short(0, 0, 0), fit];
        if (mirrored)
        {
            chain = [.. Enumerable.Reverse(chain).Select((label, sequence) => label with
            {
                Sequence = sequence,
                Origin = new LabelPoint(-label.Origin.X, label.Origin.Y),
                DefaultPosition = new LabelPoint(-label.DefaultPosition.X, label.DefaultPosition.Y),
            })];
        }

        return chain;
    }

    private static LayoutLabel Short(int id, double x, int sequence = 0) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

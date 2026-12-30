using AutoDimensionModule.Lines;
using AutoDimensionModule.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelGeometryTests
{
    [Fact]
    public void LeaderStemThroughNeighborBoxIsNotAConflictWhenBoxesDoNotOverlap()
    {
        LabelCandidate fit = Box(1, 0, 6, 1);
        LabelCandidate raised = Box(0.7, 1, 5.6, 2) with
        {
            HasLeader = true,
            Origin = new LabelPoint(8, 0),
            Elbow = new LabelPoint(5.6, 1),
            End = new LabelPoint(0.7, 1),
        };
        Assert.False(fit.Box.Intersects(raised.Box));
        Assert.False(LabelGeometry.Conflicts(fit, raised));
    }

    [Theory]
    [InlineData(1, 0, 2, 1, false)]
    [InlineData(0.5, 0, 1.5, 1, true)]
    [InlineData(0.2, 0.2, 0.8, 0.8, true)]
    [InlineData(0, 1.0005, 1, 2, false)]
    public void AxisFramesMatchBoxIntersects(double minX, double minY, double maxX, double maxY, bool expected)
    {
        var box = new XyBox(0, 0, 1, 1);
        var other = new XyBox(minX, minY, maxX, maxY);
        Assert.Equal(expected, box.Intersects(other));
        Assert.Equal(expected, LabelQuad.FromBox(box).Intersects(LabelQuad.FromBox(other)));
    }

    [Fact]
    public void DiagonalCandidateFrameFollowsDimensionAxis()
    {
        double s = Math.Sqrt(0.5);
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(s, -s), new LabelPoint(s, s), 3, 1, 0.1);
        LabelQuad frame = LabelCandidates.CreateDefaultCandidate(label).Frame;
        Assert.Equal(label.Along, frame.Axis);
        Assert.Equal(1.5, frame.HalfWidth, 9);
        Assert.Equal(0.5, frame.HalfHeight, 9);
        Assert.Equal(0.4, (frame.Center - origin).Dot(frame.Up), 9);
        Assert.Equal(0, (frame.Center - origin).Dot(frame.Axis), 9);
    }

    [Fact]
    public void ConflictCountTakesEachLabelPairOnceIncludingLeaders()
    {
        LabelCandidate first = Box(0, 0, 2, 1);
        LabelCandidate overlapping = Box(1, 0, 3, 1);
        LabelCandidate leaderA = Box(10, 2, 11, 3) with { Row = 1, HasLeader = true, Origin = new LabelPoint(10, 0), Elbow = new LabelPoint(12, 2), End = new LabelPoint(11, 2) };
        LabelCandidate leaderB = Box(13, 2, 14, 3) with { Row = 1, HasLeader = true, Origin = new LabelPoint(12, 0), Elbow = new LabelPoint(10, 2), End = new LabelPoint(13, 2) };

        Assert.False(leaderA.Frame.Intersects(leaderB.Frame));
        Assert.Equal(2, LabelGeometry.CountConflicts([first, overlapping, leaderA, leaderB], static (_, _) => 0));
        // Текст на своей линии: его выноска сливается с линией и никому не мешает.
        Assert.False(LabelGeometry.Conflicts(leaderA with { Row = 0 }, leaderB));
        Assert.False(LabelGeometry.Conflicts(leaderA, leaderB with { Row = 0 }));
    }

    [Fact]
    public void ConflictPairsMatchBruteForceOverAllPairs()
    {
        var random = new Random(7);
        LabelCandidate[] labels = [.. Enumerable.Range(0, 300).Select(_ =>
        {
            double x = random.NextDouble() * 40, y = random.NextDouble() * 40;
            LabelCandidate box = Box(x, y, x + 1 + (random.NextDouble() * 3), y + 1);
            return random.Next(3) > 0 ? box : box with
            {
                Row = 1,
                HasLeader = true,
                Origin = new LabelPoint(x + (random.NextDouble() * 6) - 3, y - 2),
                Elbow = new LabelPoint(x, y),
                End = new LabelPoint(x + 1, y),
            };
        })];
        var expected = new List<(int, int)>();
        for (int i = 0; i < labels.Length; i++)
        {
            for (int j = i + 1; j < labels.Length; j++)
            {
                if (LabelGeometry.Conflicts(labels[i], labels[j]))
                {
                    expected.Add((i, j));
                }
            }
        }

        Assert.NotEmpty(expected);
        Assert.Equal(expected, LabelGeometry.FindConflictPairs(labels, static (_, _) => 0).OrderBy(static pair => pair));
    }

    [Fact]
    public void ConflictCountAddsEachLabelObstaclePairOnce()
    {
        LabelQuad[] obstacles = [LabelQuad.FromBox(new XyBox(0.5, 0, 0.6, 5)), LabelQuad.FromBox(new XyBox(0.7, 0, 0.8, 5)), LabelQuad.FromBox(new XyBox(9, 9, 10, 10))];
        LabelCandidate label = Box(0, 0, 1, 1);

        Assert.Equal(2, LabelGeometry.CountObstacleHits(label.Frame, obstacles));
        Assert.Equal(2, LabelGeometry.CountConflicts([label], (_, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, obstacles)));
    }

    [Fact]
    public void ReadBackPositionMovesFrameAndLeaderTailButNotOrigin()
    {
        LabelCandidate planned = Box(0, 2, 2, 3) with { HasLeader = true, Origin = new LabelPoint(1, 0), Elbow = new LabelPoint(1, 2), End = new LabelPoint(0, 2) };

        LabelCandidate read = LabelForecast.WithActualPosition(planned, new LabelPoint(1.5, 2.5));

        Assert.Equal(new LabelPoint(1.5, 2.5), read.Position);
        Assert.Equal(new LabelPoint(1.5, 2.5), read.Frame.Center);
        Assert.Equal(new LabelPoint(1.5, 2), read.Elbow);
        Assert.Equal(new LabelPoint(0.5, 2), read.End);
        Assert.Equal(planned.Origin, read.Origin);
        Assert.Equal(planned.Frame.HalfWidth, read.Frame.HalfWidth);
    }

    [Fact]
    public void ConflictNamesListEachPairOnceAndDiffKeepsRepeats()
    {
        LabelCandidate first = Box(0, 0, 2, 1);
        LabelCandidate second = Box(1, 0, 3, 1);
        LabelQuad[] obstacles = [LabelQuad.FromBox(new XyBox(0.5, 0, 0.6, 5)), LabelQuad.FromBox(new XyBox(2.5, 0, 2.6, 5))];

        string[] names = LabelGeometry.DescribeConflicts([first, second], ["#2@10", "#1@20"], (_, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, obstacles));

        Assert.Equal(["#1@20×#2@10", "#1@20×obstacle", "#2@10×obstacle"], names);
        (string[] onlyForecast, string[] onlyFact) = LabelGeometry.CompareConflictSets(["a", "b", "b"], ["b", "c"]);
        Assert.Equal(["a", "b"], onlyForecast);
        Assert.Equal(["c"], onlyFact);
    }

    [Fact]
    public void ChainCountDiffListsOnlyChainsWithDifferentLabelCounts()
    {
        Assert.Equal(["#2 1→0", "#3 0→1", "#7 1→2"], LabelGeometry.DescribeChainCountDifferences(
            ["#1@10", "#1@20", "#2@5", "#7@1"],
            ["#1@10", "#1@20", "#3@5", "#7@1", "#7@2"]));
    }

    [Fact]
    public void PlacedOnlyInForecastNamesFactLabelsAndObstaclesUnderPlannedFrame()
    {
        LabelCandidate planned = Box(10, 0, 12, 1) with { Row = 0, Step = 3, Side = 1 };
        LabelCandidate stayed = Box(0, 0, 2, 1);
        LabelCandidate blocker = Box(11, 0, 13, 1);
        LabelCandidate far = Box(30, 0, 32, 1);
        LabelObstacle wall = new(LabelQuad.FromBox(new XyBox(11.5, -1, 11.6, 2)), "wall ElementId=5");
        LabelObstacle away = new(LabelQuad.FromBox(new XyBox(50, -1, 51, 2)), "column ElementId=6");
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, 0.1);
        LayoutLabel[] inputs = [label, label, label];
        var factTrace = new LabelTrace { Rank = 2 };
        factTrace.RecordRejection(planned with { CandidateKey = "fact" }, 1, otherChain: true);
        var forecast = new ConflictReport([], new Dictionary<string, string>(), ["#48@3412", "#468@100", "#9@1"], [planned, far, far], [true, true, false], [[], [], []], inputs, [new LabelTrace { Rank = 1 }, new LabelTrace { Rank = 0 }, null]);
        var fact = new ConflictReport([], new Dictionary<string, string>(), ["#48@3412", "#468@100", "#9@1"], [stayed, blocker, far], [false, true, false], [[wall, away], [], []], inputs, [factTrace, new LabelTrace { Rank = 0 }, null]);

        Assert.Equal(
            ["#48@3412 row 0 step 3 side 1 along 0: fact labels #468@100; obstacles wall ElementId=5; fact reject in this slot: label #468@100 (rank 0, result row 0 step 0 side 1 along 0); rank forecast 1, fact 2"],
            LabelGeometry.FindLabelsPlacedOnlyInForecast(forecast, fact));
        (int count, string[] lines) = LabelGeometry.DescribeInputDifferences(forecast, fact, max: 5);
        Assert.Equal(1, count);
        Assert.Equal(["#48@3412: forecast rank 1, role FitLong along=None on line None, obstacles 0; fact rank 2, role FitLong along=None on line None, obstacles 2"], lines);
    }

    [Fact]
    public void PlacementDiffShowsFirstDivergenceEvenWhenBothLabelsWerePlaced()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelCandidate planned = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate changed = planned with { Position = new LabelPoint(1, 2), Row = 1, Step = 1 };
        var forecast = new ConflictReport([], new Dictionary<string, string>(), ["#2@20", "#1@10", "#3@30"], [planned, planned, planned], [true, true, true], [[], [], []], [label, label, label], [new LabelTrace { Rank = 2 }, new LabelTrace { Rank = 0 }, new LabelTrace { Rank = 1 }]);
        var fact = new ConflictReport([], new Dictionary<string, string>(), ["#1@10", "#3@30", "#2@20"], [changed, planned with { Position = new LabelPoint(1e-10, 0) }, changed], [true, true, true], [[], [], []], [label, label, label], [new LabelTrace { Rank = 0 }, new LabelTrace { Rank = 1 }, new LabelTrace { Rank = 2 }]);

        (int count, string[] lines) = LabelGeometry.DescribePlacementDifferences(forecast, fact, max: 1);

        Assert.Equal(2, count);
        Assert.StartsWith("#1@10: rank forecast 0, fact 0;", Assert.Single(lines));
        Assert.Contains("row 0 step 0", lines[0]);
        Assert.Contains("row 1 step 1", lines[0]);
        Assert.Contains("fact reject in forecast slot: slot not checked", lines[0]);
    }

    [Theory]
    [InlineData(1e-12)]
    [InlineData(-1e-12)]
    public void PlacementDiffIgnoresAlongShiftNoiseAtTheSamePosition(double shift)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelCandidate planned = LabelCandidates.CreateDefaultCandidate(label);
        var forecast = new ConflictReport([], new Dictionary<string, string>(), ["#1@0"], [planned], [true], [[]], [label], [null]);
        var fact = forecast with { Final = [planned with { AlongShift = shift }] };

        (int count, string[] lines) = LabelGeometry.DescribePlacementDifferences(forecast, fact, max: 10);

        Assert.Equal(0, count);
        Assert.Empty(lines);
    }

    [Theory]
    [InlineData(0.0007, 0)]
    [InlineData(0.0011, 1)]
    public void PlacementDiffAllowsMillimetreProjectionQuantization(double differenceMm, int expected)
    {
        var label = new LayoutLabel(0, 0, 0, 10, default, default, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelCandidate planned = LabelCandidates.CreateDefaultCandidate(label);
        var forecast = new ConflictReport([], new Dictionary<string, string>(), ["#1@0"], [planned], [true], [[]], [label], [null]);
        var fact = forecast with { Final = [planned with { Position = planned.Position + new LabelPoint(differenceMm / 304.8, 0) }] };

        (int count, _) = LabelGeometry.DescribePlacementDifferences(forecast, fact, max: 10);

        Assert.Equal(expected, count);
    }

    [Fact]
    public void PlacementTextGivesDefaultAndChosenInLabelAxesWithRowStepSide()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, new LabelPoint(0, 1), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, 0.1);
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate chosen = snapshot with { Position = new LabelPoint(0.5, 2), Row = 1, Step = 2, Side = -1 };

        Assert.Equal("default 0.00/304.80 -> 152.40/609.60 row 1 step 2 side -1", LabelGeometry.DescribePlacement(label, snapshot, chosen));
    }

    private static LabelCandidate Box(double minX, double minY, double maxX, double maxY)
    {
        var box = new XyBox(minX, minY, maxX, maxY);
        var position = new LabelPoint((minX + maxX) * 0.5, (minY + maxY) * 0.5);
        return new LabelCandidate(position, LabelQuad.FromBox(box), position, position, position, false, 0, 0);
    }

    [Fact]
    public void CreateDimensionLineQuadComputesExpectedCenterAndDimensions()
    {
        LabelQuad quad = LabelGeometry.CreateDimensionLineQuad(1000, 5000, 2000, 1, 0, overhangMm: 50);
        Assert.Equal(1, quad.Axis.X);
        Assert.Equal(0, quad.Axis.Y);
        Assert.Equal(UnitManager.MmToFoot(2050), quad.HalfWidth);
        Assert.Equal(UnitManager.MmToFoot(1.0), quad.HalfHeight);
        Assert.Equal(UnitManager.MmToFoot(3000), quad.Center.X);
        Assert.Equal(UnitManager.MmToFoot(2000), quad.Center.Y);
    }

    [Fact]
    public void CountDimensionLineHitsIgnoresOwnChainRow0PositiveSideAndHitsNeighbor()
    {
        var label = new LayoutLabel(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelCandidate candidate = LabelCandidates.CreateDefaultCandidate(label);
        ChainDimensionLine ownLine = new(0, candidate.Frame);
        ChainDimensionLine neighborLine = new(1, candidate.Frame);

        int ownHits = LabelGeometry.CountDimensionLineHits(0, candidate, [ownLine]);
        int neighborHits = LabelGeometry.CountDimensionLineHits(0, candidate, [neighborLine]);

        Assert.Equal(0, ownHits);
        Assert.Equal(1, neighborHits);

        LabelCandidate row1Candidate = candidate with { Row = 1 };
        int ownRow1Hits = LabelGeometry.CountDimensionLineHits(0, row1Candidate, [ownLine]);
        Assert.Equal(1, ownRow1Hits);

        LabelCandidate row0NegativeSideCandidate = candidate with { Side = -1 };
        int ownRow0NegativeSideHits = LabelGeometry.CountDimensionLineHits(0, row0NegativeSideCandidate, [ownLine]);
        Assert.Equal(1, ownRow0NegativeSideHits);
    }

    [Fact]
    public void CreateDimensionLineQuadFromMidAndDirectionComputesExpectedQuad()
    {
        var mid = new LabelPoint(5, 10);
        var dir = new LabelPoint(1, 0);
        LabelQuad quad = LabelGeometry.CreateDimensionLineQuad(mid, dir, halfLengthFt: 2.0, overhangFt: 0.5);

        Assert.Equal(mid, quad.Center);
        Assert.Equal(dir, quad.Axis);
        Assert.Equal(2.5, quad.HalfWidth);
        Assert.Equal(UnitManager.MmToFoot(LabelLayoutConfig.DimensionLineHalfThicknessMm), quad.HalfHeight);
    }
}

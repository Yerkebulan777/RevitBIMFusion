using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LedgerSegmentationTests
{
    [Fact]
    public void ShortRemainderCannotOwnTheOnlyCopyOfANeighborsMeasurement()
    {
        ChainFact[] chains = [Chain(0, 0, 0.5, 0, 100, 1000), Chain(1, 500, 0, 0, 100), Chain(2, -500, 1, 100, 1000)];
        bool Discard(ReferenceLedger.LedgerPiece piece) => piece.Chain == 0 && piece.References.SequenceEqual([0, 1]);
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains,
            pieces => ScorePieces(chains, pieces, (chain, _, _) => chains[chain].Score),
            _ => new PlanKey(0, 0, 0, 0), isDiscarded: Discard);

        Assert.Contains(plan.Pieces, piece => piece.Chain == 1 && !Discard(piece));
    }
    [Fact]
    public void InteriorDuplicateKeepsBothDistinctAdjacentMeasurements()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000, 3000), Chain(1, 500, 1, 1000, 2000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Single(plan.Pieces, piece => piece.Chain == 0);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(piece => piece.Chain == 0).References);
    }

    [Fact]
    public void CrossWallFacesAreRetainedOnEachChain()
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000, 1200, 2000);
        first = first with { Witnesses = [first.Witnesses[0], first.Witnesses[1] with { Host = WitnessHost.Crossing, HostId = 42, CrossesLine = true }, first.Witnesses[2] with { Host = WitnessHost.Crossing, HostId = 42 }, first.Witnesses[3]] };
        ChainFact[] chains = [first, Chain(1, 500, 1, 1000, 1200) with { IsPerimeter = true }];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(piece => piece.Chain == 0).References);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CrossingWallEndIsTrimmedForHigherPriorityLine(bool end)
    {
        ChainFact first = Chain(0, 0, 0, end ? [0, 800, 1000] : [0, 200, 1000]);
        int edge = end ? 2 : 0;
        WitnessFact[] witnesses = [.. first.Witnesses];
        witnesses[edge] = witnesses[edge] with { Host = WitnessHost.Crossing, HostId = 42, CrossesLine = true };
        witnesses[1] = witnesses[1] with { Host = WitnessHost.Crossing, HostId = 42 };
        first = first with { Witnesses = witnesses };
        ChainFact other = Chain(1, 500, 1, end ? [800, 1000] : [0, 200]) with { IsPerimeter = true };
        // Та же стена 42 на второй линии.
        ChainFact[] chains = [first, other with { Witnesses = [.. other.Witnesses.Select(witness => witness with { HostId = 42 })] }];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(end ? [0, 1] : [1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 1).References);
    }
    [Fact]
    public void DuplicatesAtSameEndAreTrimmedOneByOnePastCrossingWall()
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000, 2000, 3000);
        WitnessFact[] faces = [.. first.Witnesses];
        faces[2] = faces[2] with { Host = WitnessHost.Crossing, CrossesLine = true };
        first = first with { Witnesses = faces };
        ChainFact[] chains = [first, Chain(1, 500, 1, 1000, 2000, 3000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal(2, plan.RemovedSegments);
        AssertCoverageAndNoDuplicates(chains, plan);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreviouslyTrimmedCrossingFaceDoesNotBlockOtherEnd(bool reverse)
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000, 2000, 3000);
        WitnessFact[] faces = [.. first.Witnesses];
        int end = reverse ? 3 : 0;
        faces[end] = faces[end] with { Host = WitnessHost.Crossing, CrossesLine = true };
        first = first with { Witnesses = faces };
        ChainFact[] chains = [first,
            Chain(1, 500, 1, reverse ? [2000, 3000] : [0, 1000]),
            Chain(2, -500, 0.5, reverse ? [0, 1000] : [2000, 3000])];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal(2, plan.RemovedSegments);
        AssertCoverageAndNoDuplicates(chains, plan);
    }
    [Fact]
    public void UnsafeInteriorRemovalDoesNotStopIndependentEndTrimming()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000, 3000), Chain(1, 500, 1, 1000, 2000),
            Chain(2, 5000, 0, 0, 1000, 2000), Chain(3, 5500, 0.5, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 2).References);
    }

    [Fact]
    public void EndDuplicateShortensChainWithoutInventingLongerMeasurement()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 1, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([1, 2], plan.Pieces[0].References);
        Assert.Equal([0, 1], plan.Pieces[1].References);
        Assert.Equal(1, plan.RemovedSegments);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void RemovedMiddleWitnessCannotRemoveThirtyTwoMillimetreNeighbor(int a, int b, int c)
    {
        ChainFact[] source = [Chain(0, 0, 1, 0, 1000), Chain(1, 500, 0.5, 16, 1000), Chain(2, 1000, 0, 32, 1000)];
        ChainFact[] chains = [source[a], source[b], source[c]];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([0L, 2L], plan.Pieces.Select(piece => chains[piece.Chain].DimensionId).Order());
        Assert.Equal(1, plan.RemovedSegments);
    }

    [Fact]
    public void ScoreAndDensityAreRecalculatedBeforeNextOwnershipChoice()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 100, 200), Chain(1, 500, 1, 0, 100), Chain(2, 1000, 0.5, 100, 200)];
        var recalculated = new List<(int Chain, int[] References, double Density)>();
        var contexts = new List<int[]>();
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, references, currentPieces) =>
        {
            double[] positions = [.. references.Select(index => chains[chain].Witnesses[index].AlongMm)];
            double meanDensity = chain == 0 && references.Length == 2 ? 1 : chains[chain].Score!.Value.MeanDensity;
            DimLineScore score = DimLineScore.Calculate(3000, null, DimensionReferenceDensity.MeasureSpacing(positions)) with { MeanDensity = meanDensity };
            recalculated.Add((chain, references, score.StepDensity));
            contexts.Add([.. currentPieces.Select(piece => piece.Chain)]);
            return score;
        });
        Assert.Equal([0, 1], plan.Pieces.Select(piece => piece.Chain));
        Assert.Equal([1, 2], plan.Pieces[0].References);
        Assert.Equal(2, plan.RemovedSegments);
        Assert.Contains(contexts, context => context.Order().SequenceEqual([0, 1]));
        Assert.Contains(contexts, context => context.Order().SequenceEqual([0, 1, 2]));
        Assert.Contains(recalculated, entry => entry.Chain == 0 && entry.References.SequenceEqual([0, 1, 2]) && Math.Abs(entry.Density + 7.0 / 9) < 1e-9);
        Assert.Contains(recalculated, entry => entry.Chain == 0 && entry.References.SequenceEqual([1, 2]) && Math.Abs(entry.Density + 7.0 / 9) < 1e-9);
    }

    [Fact]
    public void SharedEndForDifferentMeasurementsStaysOnBothChains()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 1000, 2000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(2, plan.Pieces.Length);
        Assert.All(plan.Pieces, piece => Assert.Equal([0, 1], piece.References));
        Assert.Equal(0, plan.RemovedSegments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualPriorityElectsOwnerWhileUnknownScoreKeepsAndDiagnoses(bool unknown)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => unknown ? null : chains[chain].Score);
        Assert.Equal(unknown ? 2 : 1, plan.Pieces.Length);
        Assert.Equal(unknown ? 0 : 1, plan.RemovedSegments);
        Assert.Equal(unknown, plan.Issues.Length > 0);
    }

    [Fact]
    public void TwoPerimetersUseTheSameSegmentRules()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000) with { IsPerimeter = true }, Chain(1, 500, 1, 0, 1000) with { IsPerimeter = true }];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(1, plan.RemovedSegments);
    }

    [Fact]
    public void InternalEndConflictElectsOneOwnerWithoutLosingDistinctNeighbors()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 0, -500, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 1).References);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void CompleteRepresentativeIgnoresForeignOwnersOfIndividualFaces()
    {
        ChainFact[] chains =
        [Chain(0, 0, 0, 13450, 14150, 14350), Chain(1, 500, 0.5, 13000, 13450, 14150, 15000),
            Chain(2, 1000, 1, 12000, 13450, 14000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(piece => piece.Chain == 1).References);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(piece => piece.Chain == 2).References);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void ConflictingInternalEndBonusesUseCoveredMeasurementLineScore()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 13450, 14150, 14350), Chain(1, 500, 0.25, 13000, 13450, 14150)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(piece => piece.Chain == 1).References);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void OpposedGridPrioritiesElectOwnerByCompleteResultQuality()
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000);
        ChainFact second = Chain(1, 500, 1, 0, 1000);
        first = first with { Witnesses = [first.Witnesses[0] with { Host = WitnessHost.Grid }, first.Witnesses[1]] };
        second = second with { Witnesses = [second.Witnesses[0], second.Witnesses[1] with { Host = WitnessHost.Grid }] };
        ChainFact[] chains = [first, second];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Single(plan.Pieces);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void OpposedCornerAndCrossingBonusesElectOwnerWithoutMeasurementLoss()
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000, 2000);
        ChainFact second = Chain(1, 500, 0, -500, 0, 1000);
        first = first with { Witnesses = [first.Witnesses[0] with { IsCorner = true, CrossesLine = true }, first.Witnesses[1], first.Witnesses[2]] };
        second = second with { Witnesses = [second.Witnesses[0], second.Witnesses[1], second.Witnesses[2] with { IsCorner = true, CrossesLine = true }] };
        ChainFact[] chains = [first, second];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void AtomicOwnerPieceLocksBothMeasurementsBeforeNeighbourScoresChange(int a, int b, int c)
    {
        ChainFact[] source = [Chain(0, 0, 1, 0, 1000), Chain(1, 500, 0.5, 0, 1000, 2000), Chain(2, 1000, 1, 1000, 2000)];
        ChainFact[] chains = [source[a], source[b], source[c]];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, pieces) =>
        {
            int id = (int)chains[chain].DimensionId;
            if (id == 1)
            {
                return new DimLineScore(1, 1, 1000) { MeanDensity = 0.5 };
            }
            int competitor = id == 0 ? 2 : 0;
            bool crowded = pieces.Any(piece => chains[piece.Chain].DimensionId == competitor);
            return new DimLineScore(1, 1, 1000, Crowding: crowded ? -1 : 0) { MeanDensity = 1 };
        });
        Assert.Equal(1, chains[Assert.Single(plan.Pieces).Chain].DimensionId);
        Assert.Equal(2, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    public static IEnumerable<object[]> TiedRepresentativePermutations()
    {
        for (int a = 0; a < 5; a++)
        {
            for (int b = 0; b < 5; b++)
            {
                for (int c = 0; c < 5; c++)
                {
                    for (int d = 0; d < 5; d++)
                    {
                        for (int e = 0; e < 5; e++)
                        {
                            int[] order = [a, b, c, d, e];
                            if (order.Distinct().Count() == 5)
                            {
                                yield return [order];
                            }
                        }
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(TiedRepresentativePermutations))]
    public void EveryRepresentativePermutationElectsTheSamePhysicalOwners(int[] order)
    {
        ChainFact[] source =
        [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0.50, 0, 1000), Chain(2, 1000, 0.48, 0, 1000),
            Chain(3, 1500, 0, 2000, 3000), Chain(4, 2000, 0.54, 2000, 3000)];
        ChainFact[] chains = [.. order.Select(index => source[index])];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal([2L, 4L], plan.Pieces.Select(piece => chains[piece.Chain].DimensionId).Order());
        Assert.Equal(3, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void QualityRanksEveryEligibleOwnerWithoutTopKOrCanonicalPruning()
    {
        ChainFact[] chains = [.. Enumerable.Range(0, 9).Select(index => Chain(index, index * 300, 0, 0, 1000))];
        var evaluated = new HashSet<int>();
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score, pieces =>
        {
            int owner = Assert.Single(pieces).Chain;
            evaluated.Add(owner);
            return new PlanKey(owner == 8 ? 0 : 1, 0, 0, 0);
        });
        Assert.Equal(Enumerable.Range(0, 9), evaluated.Order());
        Assert.Equal(9, plan.QualityEvaluations);
        Assert.Equal(8, Assert.Single(plan.Pieces).Chain);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void CloseSupportChainsStartFromOriginalEdgesAndNeverLoseLockedRepresentatives(int count)
    {
        ChainFact[] chains = [.. Enumerable.Range(0, count).Select(index => Chain(index, index * 500, 0, index * 16, 1000 + index * 16))];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            pieces => new PlanKey(pieces.Any(piece => piece.Chain == 1) && pieces.All(piece => piece.Chain != 0 && piece.Chain != 2) ? 0 : 1, 0, 0, 0));
        Assert.Equal(count == 3 ? [1] : [1, 3], plan.Pieces.Select(piece => piece.Chain).Order());
        Assert.Equal(2, plan.RemovedSegments);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(0, 3000, 1)]
    [InlineData(0, 3000.0001, 2)]
    [InlineData(29.999, 500, 1)]
    [InlineData(30, 500, 1)]
    [InlineData(30.001, 500, 2)]
    public void DirectRepresentativesRespectStrictSupportAndInclusiveNeighborLimits(double shift, double perp, int retained)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, perp, 0, shift, 1000 + shift)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);
        Assert.Equal(retained, plan.Pieces.Length);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void EqualScoreUnambiguousSchedulingKeepsPriorityWithoutQualityCalls()
    {
        ChainFact[] chains =
        [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 0, 1000), Chain(2, 10000, 0, 2000, 3000), Chain(3, 10500, 1, 2000, 3000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            _ => throw new InvalidOperationException("Equal score across independent components needs no result-quality tie break."));
        Assert.Equal([1, 3], plan.Pieces.Select(piece => piece.Chain).Order());
        Assert.Equal(0, plan.QualityEvaluations);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void UnequalUnambiguousSchedulingKeepsScorePriorityWithoutQualityCalls()
    {
        ChainFact[] chains =
        [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 0, 1000), Chain(2, 10000, 0, 2000, 3000), Chain(3, 10500, 0.5, 2000, 3000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            _ => throw new InvalidOperationException("Unequal unambiguous score priorities need no result-quality tie break."));
        Assert.Equal([1, 3], plan.Pieces.Select(piece => piece.Chain).Order());
        Assert.Equal(0, plan.QualityEvaluations);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void UnknownTrialQualityDoesNotReplaySnapshotEvaluation()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        var evaluations = new Dictionary<IReadOnlyList<ReferenceLedger.LedgerPiece>, int>();
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains, pieces =>
        {
            evaluations[pieces] = evaluations.TryGetValue(pieces, out int count) ? count + 1 : 1;
            return ScorePieces(chains, pieces, (chain, _, _) => chains[chain].Score);
        }, _ => null);

        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal(0, plan.RemovedSegments);
        Assert.All(evaluations, entry => Assert.Equal(1, entry.Value));
    }

    [Fact]
    public void UnknownTrialQualityReturnsOriginalScoredSources()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        DimLine?[]? original = null;
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains, pieces =>
        {
            DimLine?[] sources = ScorePieces(chains, pieces, (chain, _, _) => chains[chain].Score);
            original ??= sources;
            return sources;
        }, _ => null);
        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal(0, plan.RemovedSegments);
        Assert.Equal(2, plan.QualityEvaluations);
        Assert.NotEmpty(plan.Issues);
        Assert.All(plan.Issues, issue => Assert.Contains("quality unavailable", issue.Reason));
        for (int i = 0; i < plan.Pieces.Length; i++)
        {
            Assert.Same(original![i], plan.Pieces[i].Source);
            Assert.Equal(chains[plan.Pieces[i].Chain].Score, plan.Pieces[i].Source!.Score);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConsistentGridOrPerimeterPriorityDoesNotEnterQualityCompetition(bool perimeter)
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000) with { IsPerimeter = perimeter };
        ChainFact second = Chain(1, 500, 1, 0, 1000);
        if (!perimeter)
        {
            second = second with { Witnesses = [.. second.Witnesses.Select(witness => witness with { Host = WitnessHost.Grid })] };
        }
        ChainFact[] chains = [first, second];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            _ => throw new InvalidOperationException("Consistent hard priorities must not enter quality competition."));
        Assert.Equal(0, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(0, plan.QualityEvaluations);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void HigherWeightEndpointsKeepSegmentWithoutQualityCompetition(int heavier)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 0, 1000)];
        int lighter = 1 - heavier;
        chains[lighter] = chains[lighter] with { Witnesses = [.. chains[lighter].Witnesses.Select(witness => witness with { Weight = BoundaryWeight.Auxiliary })] };
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            _ => throw new InvalidOperationException("Weight priority must not enter quality competition."));
        Assert.Equal(heavier, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(0, plan.QualityEvaluations);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void EndpointConflictComparesRawScoreLoserOutsideThePrimaryBand()
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000);
        ChainFact second = Chain(1, 500, 1, 0, 1000);
        first = first with { Witnesses = [first.Witnesses[0] with { Host = WitnessHost.Grid }, first.Witnesses[1]] };
        second = second with { Witnesses = [second.Witnesses[0], second.Witnesses[1] with { Host = WitnessHost.Grid }] };
        ChainFact[] chains = [first, second];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score,
            pieces => new PlanKey(Assert.Single(pieces).Chain == 0 ? 0 : 1, 0, 0, 0));
        Assert.Equal(0, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(2, plan.QualityEvaluations);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void TwentyEqualEdgesCompareBothCompleteOwnerPiecesOnlyOnce()
    {
        double[] positions = [.. Enumerable.Range(0, 21).Select(index => index * 1000d)];
        ChainFact[] chains = [Chain(0, 0, 0, positions), Chain(1, 500, 0, positions)];
        var owners = new List<int>();
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score, pieces =>
        {
            ReferenceLedger.LedgerPiece owner = Assert.Single(pieces);
            Assert.Equal(21, owner.References.Length);
            owners.Add(owner.Chain);
            return new PlanKey(owner.Chain == 1 ? 0 : 1, 0, 20, 0);
        });
        Assert.Equal([0, 1], owners.Order());
        Assert.Equal(2, plan.QualityEvaluations);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(20, plan.RemovedSegments);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void ChainedOwnershipKeepsEveryDistinctMeasurement()
    {
        ChainFact[] chains =
        [
            Chain(0, -2000, 0, 1000, 1200),
            Chain(1, 0, 1, [700, 1000, 1300]),
            Chain(2, 1500, 0.5, [0, 1000, 2000]),
        ];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);

        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Fact]
    public void ChainedOwnershipWithCoveredMiddleReportsIssueAndDoesNotSplit()
    {
        ChainFact[] chains =
        [
            Chain(0, -2000, 0, 1000, 1200),
            Chain(1, 0, 1, [700, 850, 1000, 1300]),
            Chain(2, 1500, 0.5, [0, 700, 1000, 1300, 2000]),
        ];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);

        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.NotEmpty(plan.Issues);
        Assert.All(plan.Pieces.GroupBy(piece => piece.Chain), group => Assert.Single(group));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullyCoveredChainRemovesOnlyItsDuplicateSegment(bool corners)
    {
        ChainFact[] chains = [Chain(0, -150, 0, 1000, 2000), Chain(1, 150, 1, 0, 1000, 2000, 4000)];
        chains = [.. chains.Select(chain => chain with
        {
            Witnesses = [.. chain.Witnesses.Select(witness => witness with { IsCorner = corners })],
        })];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);

        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal([0, 1, 2, 3], plan.Pieces[0].References);
        Assert.Equal(1, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(5000)]
    public void GridPairAndIntermediateWallKeepDistinctMeasurements(double perpMm)
    {
        ChainFact gridOnly = Chain(0, -150, 0, 0, 3000);
        gridOnly = gridOnly with { Witnesses = [.. gridOnly.Witnesses.Select(witness => witness with { Host = WitnessHost.Grid })] };
        ChainFact measured = Chain(1, perpMm, 1, 0, 1500, 3000);
        measured = measured with { Witnesses = [measured.Witnesses[0] with { Host = WitnessHost.Grid }, measured.Witnesses[1], measured.Witnesses[2] with { Host = WitnessHost.Grid }] };
        ChainFact[] chains = [gridOnly, measured];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);

        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal(0, plan.RemovedSegments);
        Assert.Empty(plan.Issues);
        AssertCoverageAndNoDuplicates(chains, plan);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 2)]
    public void DuplicateSegmentsCompeteOnlyWhenChainsShareRoomOrHost(bool sharedRoom, bool sharedHost, int expectedPieces)
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000) with { RoomIds = [1], ReferenceElementIds = [10] };
        ChainFact second = Chain(1, 500, 1, 0, 1000) with
        {
            RoomIds = [sharedRoom ? 1 : 2],
            ReferenceElementIds = [sharedHost ? 10 : 20],
        };
        ChainFact[] chains = [first, second];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, (chain, _, _) => chains[chain].Score);

        Assert.Equal(expectedPieces, plan.Pieces.Length);
        Assert.Equal(2 - expectedPieces, plan.RemovedSegments);
    }

    private static ReferenceLedger.SegmentPlan BuildSegments(ChainFact[] chains, Func<int, int[], IReadOnlyList<ReferenceLedger.LedgerPiece>, DimLineScore?> score, Func<IReadOnlyList<ReferenceLedger.LedgerPiece>, PlanKey?>? evaluate = null) =>
        ReferenceLedger.BuildSegments(chains, pieces => ScorePieces(chains, pieces, score), evaluate ?? (_ => new PlanKey(0, 0, 0, 0)));

    private static DimLine?[] ScorePieces(ChainFact[] chains, IReadOnlyList<ReferenceLedger.LedgerPiece> pieces, Func<int, int[], IReadOnlyList<ReferenceLedger.LedgerPiece>, DimLineScore?> score) =>
        [.. pieces.Select(piece => new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 0, 0, [])
        {
            Score = score(piece.Chain, piece.References, pieces),
            ReferenceAlongFt = [.. piece.References.Select(index => chains[piece.Chain].Witnesses[index].AlongMm / 304.8)],
        })];

    private static void AssertCoverageAndNoDuplicates(ChainFact[] chains, ReferenceLedger.SegmentPlan plan)
    {
        foreach (ReferenceLedger.LedgerPiece piece in plan.Pieces)
        {
            double[] retainedAlong = [.. piece.References.Select(index => chains[piece.Chain].Witnesses[index].AlongMm / 304.8)];
            Assert.Equal(retainedAlong, Assert.IsType<DimLine>(piece.Source).ReferenceAlongFt);
        }
        var original = chains.SelectMany((chain, index) => Edges(index, Enumerable.Range(0, chain.Witnesses.Count).ToArray())).ToArray();
        var retained = plan.Pieces.SelectMany(piece => Edges(piece.Chain, piece.References)).ToArray();
        foreach (var measurement in original)
        {
            Assert.Contains(retained, representative => Matches(measurement, representative));
        }
        for (int i = 0; i < retained.Length; i++)
        {
            for (int j = i + 1; j < retained.Length; j++)
            {
                Assert.False(retained[i].Chain != retained[j].Chain && Matches(retained[i], retained[j]));
            }
        }

        IEnumerable<(int Chain, double First, double Last)> Edges(int chain, int[] references)
        {
            for (int edge = 0; edge + 1 < references.Length; edge++)
            {
                yield return (chain, chains[chain].Witnesses[references[edge]].AlongMm, chains[chain].Witnesses[references[edge + 1]].AlongMm);
            }
        }
        bool Matches((int Chain, double First, double Last) first, (int Chain, double First, double Last) other) =>
            Math.Abs(chains[first.Chain].PerpMm - chains[other.Chain].PerpMm) <= 3000
            && Math.Abs(first.First - other.First) <= DimensionThresholds.FaceHostMm + 1e-9 && Math.Abs(first.Last - other.Last) <= DimensionThresholds.FaceHostMm + 1e-9;
    }

    // Элемент (Id 0 — «хост неизвестен», поэтому +1) — позиция, округлённая до 100 мм: тесты сдвигают одну и ту же грань на десятки мм вокруг круглой позиции.
    private static long SameElement(double alongMm) => (long)Math.Round(alongMm / 100) + 1;

    private static ChainFact Chain(int id, double perp, double center, params double[] positions) =>
        new(id, false, 1, 0, perp, [.. positions.Select(x => new WitnessFact(x, -100, 100, SameElement(x), WitnessHost.Along) { Weight = BoundaryWeight.Brickwork })],
            [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000) { MeanDensity = center })
        { ShiftNormal = new LabelPoint(0, 1) };
}

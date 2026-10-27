using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RetainedPieceOrderTests
{
    [Fact]
    public void CanonicalPiecesKeepGlobalForecastQualityAcrossEverySourcePermutation()
    {
        PlanEvaluation.Chain[] chains = Fixture();
        // Without canonical piece order this same physical view had M=10.9700 forward and 14.0945 reversed.
        PlanKey expected = Evaluate(Canonical(chains));
        foreach (int[] permutation in Permutations([0, 1, 2, 3]))
        {
            PlanEvaluation.Chain[] reordered = [.. permutation.Select((index, position) => chains[index] with
            {
                Fact = chains[index].Fact with { TraceId = 900 - position, DimensionId = 400 + position },
            })];
            Assert.Equal(expected, Evaluate(Canonical(reordered)));
        }
    }

    [Fact]
    public void CanonicalPiecesKeepPerimeterFirstAndOriginalReferenceIndices()
    {
        ChainFact[] chains = [.. Fixture().Select((chain, i) => chain.Fact with { IsPerimeter = i == 2 })];
        ReferenceLedger.LedgerPiece[] pieces = [new(0, [2, 3]), new(2, [0, 1]), new(1, [0, 1]), new(0, [0, 1])];

        ReferenceLedger.LedgerPiece[] ordered = ReferenceLedger.OrderPieces(chains, pieces);

        Assert.Equal(2, ordered[0].Chain);
        Assert.All(pieces, piece => Assert.Contains(ordered, candidate => candidate.Chain == piece.Chain && candidate.References.SequenceEqual(piece.References)));
        Assert.Equal(ordered, ReferenceLedger.OrderPieces(chains, [.. pieces.AsEnumerable().Reverse()]));
    }

    private static PlanEvaluation.Chain[] Canonical(PlanEvaluation.Chain[] chains)
    {
        ChainFact[] facts = [.. chains.Select(chain => chain.Fact)];
        ReferenceLedger.LedgerPiece[] pieces = [.. chains.Select((chain, i) => new ReferenceLedger.LedgerPiece(i, [.. Enumerable.Range(0, chain.Fact.Witnesses.Count)]))];
        return [.. ReferenceLedger.OrderPieces(facts, pieces).Select((piece, i) => chains[piece.Chain] with
        {
            Fact = chains[piece.Chain].Fact with { TraceId = i + 1 },
        })];
    }

    private static PlanKey Evaluate(PlanEvaluation.Chain[] chains)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation(chains, preparation.Forecast);
        return evaluation.EvaluatePlan([0, 1, 2, 3], [0, 0, 0, 0], true);
    }

    private static PlanEvaluation.Chain[] Fixture()
    {
        (double Perp, double[] Along)[] geometry =
        [
            (169.91993997596202, [307.6240722065903, 338.10407220659033, 368.58407220659035, 399.0640722065904, 612.4240722065905]),
            (235.36210439138213, [865.7355322320645, 1079.0955322320647, 1109.5755322320647, 1322.9355322320646, 1536.2955322320647]),
            (219.28708375696422, [315.230232808008, 345.7102328080081, 559.0702328080081, 3607.070232808008, 6655.070232808008]),
            (301.8123205524927, [45.18044013063444, 75.66044013063444, 3123.6604401306345, 3154.1404401306345, 3184.6204401306345]),
        ];
        return [.. geometry.Select((item, chain) =>
        {
            WitnessFact[] witnesses = [.. item.Along.Select((along, i) => new WitnessFact(along, -100, 100, chain * 100 + i + 1, WitnessHost.Crossing))];
            var fact = new ChainFact(chain, false, 1, 0, item.Perp, witnesses, [], 3000, "", 0, TraceId: chain) { ShiftNormal = new LabelPoint(0, 1) };
            return new PlanEvaluation.Chain(fact, LabelLayoutConfig.CreateMetrics(0.137, 1), new LabelPoint(0, 1),
                100, 1, [item.Perp], new LabelObstacles([]), new PlanXyIndex(5));
        })];
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length == 0)
        {
            yield return [];
        }
        foreach (int item in items)
        {
            foreach (int[] tail in Permutations([.. items.Where(other => other != item)]))
            {
                yield return [item, .. tail];
            }
        }
    }
}

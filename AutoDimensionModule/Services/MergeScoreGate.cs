using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

/// <summary>
/// The one minimum-score gate behind <see cref="DimensionThresholds.MergePairMinScore"/> and
/// <see cref="DimensionThresholds.MergeLineMinScore"/> for plan merge 11 and the stage-12 merges.
/// Comparisons are strict: exactly at a threshold passes.
/// </summary>
internal static class MergeScoreGate
{
    /// <summary>Check the pair first, then the rounded mean of both scores.</summary>
    internal static StayReason? Evaluate(DimLineScore line, DimPairScore pair)
        => Pair(pair) ?? Line(line, pair);

    internal static StayReason? Pair(DimPairScore pair)
    {
        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        return pairTotal < pairMin
            ? StayReason.PairScore(DimLineScore.FormatValue(pairTotal), DimLineScore.FormatValue(pairMin),
                " " + pair.FormatFactors() + " short " + DimLineScore.FormatValue(pairMin - pairTotal) + (pair.Inputs is null ? string.Empty : " inputs: " + pair.Inputs))
            : null;
    }

    internal static StayReason? Line(DimLineScore line, DimPairScore pair)
    {
        double lineMin = DimensionThresholds.MergeLineMinScore;
        double finalScore = Math.Round((line.Total + pair.Total) / 2, MidpointRounding.AwayFromZero);
        return finalScore < lineMin
            ? StayReason.LineScore(DimLineScore.FormatValue(finalScore), DimLineScore.FormatValue(lineMin),
                " line=" + DimLineScore.FormatValue(line.Total) + " (" + line.FormatCompactFactors() + ") pair=" + DimLineScore.FormatValue(pair.Total))
            : null;
    }
}

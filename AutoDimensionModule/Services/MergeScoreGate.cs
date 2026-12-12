using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

/// <summary>
/// The one minimum-score gate behind <see cref="DimensionThresholds.MergePairMinScore"/> and
/// <see cref="DimensionThresholds.MergeLineMinScore"/> for plan merge 11 and the stage-12 merges.
/// Comparisons are strict: exactly at a threshold passes. Stage-12 processing reuses
/// <see cref="IsProcessable"/> with its inclusive average floor.
/// </summary>
internal static class MergeScoreGate
{
    /// <summary>Pair branch first, then line: a pair below its minimum wins over a line below its own.</summary>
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
        return line.Total < lineMin
            ? StayReason.LineScore(DimLineScore.FormatValue(line.Total), DimLineScore.FormatValue(lineMin),
                " (" + line.FormatCompactFactors() + ") pair=" + DimLineScore.FormatValue(pair.Total))
            : null;
    }

    /// <summary>Stage 12 processes a line only at or below a floor: the rounded run average or the line minimum. Deliberately silent — no journal.</summary>
    internal static bool IsProcessable(double lineTotal, double averageFloor)
        => lineTotal <= averageFloor || lineTotal <= DimensionThresholds.MergeLineMinScore;
}

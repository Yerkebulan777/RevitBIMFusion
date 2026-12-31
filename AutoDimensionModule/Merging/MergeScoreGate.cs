using AutoDimensionModule.Lines;
using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Merging;

/// <summary>
/// The one minimum-score gate behind <see cref="DimensionThresholds.MergePairMinScore"/> and
/// <see cref="DimensionThresholds.MergeLineMinScore"/> for the CrossMerge and Dimensions merges
/// (opposing shift normals require a mean of at least <see cref="OpposingLineMinScore"/> = 0.1;
/// negative <see cref="DimLineScore.Density"/> below parents is rejected while line gating is active).
/// Comparisons are strict within <see cref="GateEpsilon"/>: exactly at a threshold passes.
/// </summary>
internal static class MergeScoreGate
{
    private const double OpposingLineMinScore = 0.1;
    private const double DensityMinScore = 0;
    private const double GateEpsilon = 1e-9;

    internal static double? ParentMinDensity(DimLine left, DimLine right)
        => left.Score is { } l && right.Score is { } r
            ? Math.Min(l.Density, r.Density)
            : null;

    /// <summary>Check the pair first, then the mean of both scores and the density floor.</summary>
    internal static StayReason? Evaluate(DimLineScore line, DimPairScore pair, bool opposingShift = false, double? parentMinDensity = null)
        => Pair(pair) ?? Line(line, pair, opposingShift, parentMinDensity);

    internal static StayReason? Pair(DimPairScore pair)
    {
        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        return pairTotal < pairMin - GateEpsilon
            ? StayReason.PairScore(DimLineScore.FormatValue(pairTotal), DimLineScore.FormatValue(pairMin),
                " " + pair.FormatFactors() + " short " + DimLineScore.FormatValue(pairMin - pairTotal) + (pair.Inputs is null ? string.Empty : " inputs: " + pair.Inputs))
            : null;
    }

    internal static StayReason? Line(DimLineScore line, DimPairScore pair, bool opposingShift = false, double? parentMinDensity = null)
    {
        double configured = DimensionThresholds.MergeLineMinScore;
        // Negative MergeLineMinScore is test-only (Settings Min = 0) and disables the line-score and density gates.
        double lineMin = opposingShift && configured >= 0
            ? Math.Max(configured, OpposingLineMinScore)
            : configured;
        double finalScore = (line.Total + pair.Total) / 2;
        if (finalScore < lineMin - GateEpsilon)
        {
            return StayReason.LineScore(DimLineScore.FormatValue(finalScore), DimLineScore.FormatValue(lineMin),
                " line=" + DimLineScore.FormatValue(line.Total) + " (" + line.FormatCompactFactors() + ") pair=" + DimLineScore.FormatValue(pair.Total));
        }

        if (configured >= 0 && line.Density < Math.Min(DensityMinScore, parentMinDensity ?? DensityMinScore) - GateEpsilon)
        {
            string parentDetail = parentMinDensity is double parent ? "<parents " + DimLineScore.FormatValue(parent) : string.Empty;
            return StayReason.LineScore(DimLineScore.FormatValue(line.Density), DimLineScore.FormatValue(DensityMinScore),
                " density" + parentDetail + " line=" + DimLineScore.FormatValue(line.Total) + " (" + line.FormatCompactFactors() + ") pair=" + DimLineScore.FormatValue(pair.Total));
        }

        return null;
    }
}

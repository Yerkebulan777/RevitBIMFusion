using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Core;

internal static class PlanVerification
{
    internal sealed record Forecast(PlanKey Key, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts);

    internal sealed record Differences(int Count, string[] Lines);

    internal sealed record Creation(bool Regressed, PlanMeasure[] Lost, int Coverage, int Total)
    {
        internal string[] LostDetails { get; init; } = [];
        internal string[] OnlyForecast { get; init; } = [];
        internal string[] OnlyFact { get; init; } = [];
        internal string[] ConflictLabels { get; init; } = [];
        internal string[] ChainCounts { get; init; } = [];
        internal Differences InputDifferences { get; init; } = new(0, []);
        internal Differences PlacementDifferences { get; init; } = new(0, []);
        internal string[] OnlyPlanned { get; init; } = [];
    }

    internal readonly record struct Applied(int U, int C, int Unread, bool Cancelled);

    internal readonly record struct ApplyCheck(int U, int C, int Unread, bool Cancelled, bool Regressed);

    internal static Creation CompareCreation(Forecast forecast, ChainFact[] landed, LabelLayoutResult solved, ConflictReport fact)
    {
        HashSet<PlanMeasure> baseline = PlanCoverage.CollectMeasuredPairs(forecast.R0Chains);
        PlanMeasure[] lost = PlanCoverage.FindLostMeasures(baseline, PlanCoverage.CollectMeasuredPairs(landed));
        (string[] onlyForecast, string[] onlyFact) = LabelGeometry.CompareConflictSets(forecast.Conflicts.Pairs, fact.Pairs);
        string[] names = [.. onlyForecast.Concat(onlyFact).SelectMany(static pair => pair.Split('×')).Where(static name => name != "obstacle").Distinct().OrderBy(static name => name, StringComparer.Ordinal).Take(12)];
        (int inputs, string[] inputLines) = LabelGeometry.DescribeInputDifferences(forecast.Conflicts, fact, max: 20);
        (int placements, string[] placementLines) = LabelGeometry.DescribePlacementDifferences(forecast.Conflicts, fact, max: 10);
        bool regressed = solved.UnresolvedCount != forecast.Key.U || solved.Placements.Length != forecast.Labels || lost.Length > 0;
        return new Creation(regressed, lost, baseline.Count - lost.Length, baseline.Count)
        {
            LostDetails = [.. lost.Take(10).Select(measure => PlanCoverage.DescribeLostMeasure(measure, forecast.R0Chains, landed))],
            OnlyForecast = onlyForecast,
            OnlyFact = onlyFact,
            ConflictLabels = [.. names.Select(name => name + ": forecast " + (forecast.Conflicts.Labels.TryGetValue(name, out string? planned) ? planned : "none")
                + "; actual " + (fact.Labels.TryGetValue(name, out string? actual) ? actual : "none"))],
            ChainCounts = LabelGeometry.DescribeChainCountDifferences(forecast.Conflicts.Names, fact.Names),
            InputDifferences = new Differences(inputs, inputLines),
            PlacementDifferences = new Differences(placements, placementLines),
            OnlyPlanned = LabelGeometry.FindLabelsPlacedOnlyInForecast(forecast.Conflicts, fact),
        };
    }

    internal static ApplyCheck CompareApply(PlanKey forecast, Applied actual)
    {
        bool regressed = actual.U > forecast.U || actual.C > forecast.C;
        return new ApplyCheck(actual.U, actual.C, actual.Unread, actual.Cancelled, regressed);
    }
}

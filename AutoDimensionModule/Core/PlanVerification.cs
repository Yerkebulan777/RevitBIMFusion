using AutoDimensionModule.Services.TextLayout;
using AutoDimensionModule.Services;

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

    internal sealed record Measurements(PlanMeasure[] Lost, PlanMeasure[] ExactLost, int Unread)
    {
        internal int DuplicateFaces { get; init; }
        internal int DuplicateSegments { get; init; }
        internal bool HasNewDuplicates { get; init; }
        internal int X { get; init; }
        internal int D => DuplicateSegments == 0 ? 1 : -1;
        internal bool MustRollback => Lost.Length > 0 || Unread > 0;
    }

    internal sealed record CompletionState(LabelViewApplyResult Layout, bool DimensionsComplete, bool TextCaptured, int ExistingCount, int SkippedExisting);

    internal static (bool QualityComplete, DimensionResult Result) CompleteRun(Creation? creation, PlanKey baseline, Applied actual, Measurements measurements, CompletionState state)
    {
        bool qualityComplete = state.ExistingCount == 0
            && (creation is null || (!creation.Regressed && creation.OnlyForecast.Length == 0 && creation.OnlyFact.Length == 0))
            && !CompareApply(baseline, actual).Regressed && measurements.X <= baseline.X && !measurements.HasNewDuplicates && measurements.D >= baseline.D
            && actual.U == 0 && actual.C == 0 && actual.Unread == 0 && state.TextCaptured && state.DimensionsComplete;
        DimensionResult result = DimensionResult.FromLayout(state.Layout, state.DimensionsComplete, visibilityCommitted: true, textCaptured: state.TextCaptured);
        return (qualityComplete, qualityComplete ? result : result with
        {
            IsComplete = false,
            Message = state.SkippedExisting > 0
                ? "Существующие размеры сохранены. Пересекающиеся цепочки пропущены; проверьте итоговое качество."
                : state.ExistingCount > 0 ? "Существующие размеры сохранены; проверьте общее качество размеров."
                : "Размеры сохранены. Есть замечания к качеству; подробности в журнале.",
        });
    }

    internal static Creation CompareCreation(Forecast forecast, ChainFact[] landed, LabelLayoutResult solved, ConflictReport fact)
    {
        HashSet<PlanMeasure> baseline = PlanCoverage.CollectMeasuredPairs(forecast.R0Chains);
        PlanMeasure[] lost = FindLostMeasurements(forecast.R0Chains, landed);
        (string[] onlyForecast, string[] onlyFact) = LabelGeometry.CompareConflictSets(forecast.Conflicts.Pairs, fact.Pairs);
        string[] names = [.. onlyForecast.Concat(onlyFact).SelectMany(static pair => pair.Split('×')).Where(static name => name != "obstacle").Distinct().OrderBy(static name => name, StringComparer.Ordinal).Take(12)];
        (int inputs, string[] inputLines) = LabelGeometry.DescribeInputDifferences(forecast.Conflicts, fact, max: 20);
        (int placements, string[] placementLines) = LabelGeometry.DescribePlacementDifferences(forecast.Conflicts, fact, max: 10);
        bool regressed = solved.UnresolvedCount != forecast.Key.U || solved.Placements.Length != forecast.Labels || lost.Length > 0 || placements > 0;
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

    internal static Measurements VerifyMeasurements(ChainFact[] expected, ChainFact[] actual, int unread, TraceIds? traceIds = null)
    {
        int faces = 0, segments = 0, crossings = 0;
        double[][] positions = [.. actual.Select(static chain => chain.Witnesses.Select(static witness => witness.AlongMm).OrderBy(static along => along).ToArray())];
        for (int i = 0; i < actual.Length; i++)
        {
            for (int j = 0; j < actual.Length; j++)
            {
                if (i == j)
                {
                    continue;
                }

                bool parallel = DimensionAnalysis.IsParallel(actual[i], actual[j]);
                crossings += DimensionAnalysis.CountWitnessCrossings(actual[i], actual[j], parallel);
                if (i < j && DimensionAnalysis.AreNeighboringChains(actual[i], actual[j]))
                {
                    (int sharedFaces, int sharedSegments) = FaceDuplicates.Count(positions[i], positions[j]);
                    faces += sharedFaces;
                    segments += sharedSegments;
                }
            }
        }

        HashSet<PlanMeasure> baseline = PlanCoverage.CollectMeasuredPairs(expected);
        HashSet<PlanMeasure> landed = PlanCoverage.CollectMeasuredPairs(actual);
        PlanMeasure[] exactLost = PlanCoverage.FindLostMeasures(baseline, landed);
        PlanMeasure[] lost = FindLostMeasurements(expected, actual);
        return new Measurements(lost, exactLost, unread) { DuplicateFaces = faces, DuplicateSegments = segments, X = crossings,
            HasNewDuplicates = segments > 0 && FaceDuplicates.HasNewSegments(expected, actual, traceIds) };
    }

    private static PlanMeasure[] FindLostMeasurements(ChainFact[] expected, ChainFact[] actual)
    {
        var lost = new HashSet<PlanMeasure>();
        foreach (ChainFact source in expected)
        {
            WitnessFact[] supports = [.. source.Witnesses.OrderBy(static witness => witness.AlongMm)];
            HashSet<PlanMeasure> ownMeasures = source.TraceId == 0 ? []
                : PlanCoverage.CollectMeasuredPairs(actual.Where(candidate => candidate.TraceId == source.TraceId));
            bool[] covered = new bool[Math.Max(0, supports.Length - 1)];
            foreach (ChainFact candidate in actual)
            {
                if (!DimensionAnalysis.AreNeighboringChains(source, candidate))
                {
                    continue;
                }

                WitnessFact[] accepted = [.. candidate.Witnesses.OrderBy(static witness => witness.AlongMm)];
                int previous = -1;
                for (int i = 0; i < supports.Length; i++)
                {
                    int match = FaceDuplicates.FindMatch(supports, i, accepted, static witness => witness.AlongMm);
                    if (i > 0 && previous >= 0 && match >= 0 && Math.Abs(match - previous) == 1)
                    {
                        covered[i - 1] = true;
                    }

                    previous = match;
                }
            }

            for (int i = 0; i < covered.Length; i++)
            {
                if (!covered[i])
                {
                    bool horizontal = Math.Abs(source.Dx) >= Math.Abs(source.Dy);
                    var measure = new PlanMeasure(horizontal, supports[i].HostId, (long)Math.Round(supports[i].AlongMm), supports[i + 1].HostId, (long)Math.Round(supports[i + 1].AlongMm));
                    if (!ownMeasures.Contains(measure))
                    {
                        _ = lost.Add(measure);
                    }
                }
            }
        }

        return [.. lost.OrderBy(static measure => !measure.Horizontal).ThenBy(static measure => measure.AlongA).ThenBy(static measure => measure.HostA).ThenBy(static measure => measure.AlongB)];
    }
}

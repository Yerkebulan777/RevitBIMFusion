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

    internal readonly record struct Applied(int U, int C, int Unread);

    internal readonly record struct ApplyCheck(int U, int C, int Unread, bool Regressed);

    internal sealed record Measurements(PlanMeasure[] Lost, PlanMeasure[] ExactLost, int Unread)
    {
        internal int DuplicateFaces { get; init; }
        internal int DuplicateSegments { get; init; }
        internal bool HasNewDuplicates { get; init; }
        internal int X { get; init; }
        internal int D => PlanKey.DuplicateRank(DuplicateFaces);
        internal bool MustRollback => Lost.Length > 0 || Unread > 0;
        internal string LostDetails => string.Join("; ", Lost.Select(static measure => measure.ToString()));
    }

    internal sealed record CompletionState(LabelViewApplyResult Layout, bool DimensionsComplete, bool TextCaptured, int ExistingCount, int SkippedExisting);

    /// <summary>Facts read from Revit after Apply: accepted chains and unread count, the pre-Apply layout (U, C) used for the fallback baseline, and the applied text check.</summary>
    internal readonly record struct Observed(ChainFact[] Chains, int UnreadMeasurements, int SolvedU, int FactC, Applied Applied);

    /// <summary>Rollback (RollbackMessage set, Result null) or keep (Result set; QualityComplete says whether it is complete).</summary>
    internal sealed record Verdict(Measurements Measurements, int Required, string? RollbackMessage, bool QualityComplete, DimensionResult? Result);

    /// <summary>Facts in, decision out. Expected set: pre-planning R0 when there is a forecast, else what placement asked of Revit. Transaction outcomes and Revit reads stay with the caller.</summary>
    internal static Verdict Judge(Forecast? forecast, Creation? creation, ChainFact[] placementExpected, Observed observed, CompletionState state, TraceIds? traceIds = null)
    {
        ChainFact[] expected = forecast?.R0Chains ?? placementExpected;
        Measurements measurements = VerifyMeasurements(expected, observed.Chains, observed.UnreadMeasurements, traceIds);
        int required = PlanCoverage.CollectMeasuredPairs(expected).Count;
        if (measurements.MustRollback)
        {
            string message = measurements.Unread > 0
                ? "Не удалось подтвердить измерение. Прежние размеры восстановлены; подробности в журнале."
                : "Потеряно нужное измерение: " + measurements.LostDetails + ". Прежние размеры восстановлены; подробности в журнале.";
            return new Verdict(measurements, required, message, false, null);
        }

        // Without a forecast the baseline is what placement asked for: its crossings and duplicates, and the pre-Apply layout (U, C).
        int expectedCrossings = VerifyMeasurements(expected, expected, unread: 0).X;
        PlanKey baseline = forecast?.Key ?? new PlanKey(observed.SolvedU, observed.FactC, required, expectedCrossings, D: PlanKey.DuplicateRank(FaceDuplicates.CountFaces(expected)));
        (bool qualityComplete, DimensionResult result) = CompleteRun(creation, baseline, observed.Applied, measurements, state);
        return new Verdict(measurements, required, null, qualityComplete, result);
    }

    /// <summary>Forecast-vs-fact log lines (Warning picks the level); pure, so the format is testable.</summary>
    internal static List<(bool Warning, string Text)> DescribeCreation(Forecast forecast, Creation creation, int factU, int factC, int factLabels)
    {
        static string Block(IEnumerable<string> lines) => string.Concat(lines.Select(static line => Environment.NewLine + line));
        List<(bool Warning, string Text)> log =
        [
            (false, $"Placement check: forecast U {forecast.Key.U}, C {forecast.Key.C}, labels {forecast.Labels}, R0 {forecast.Key.H}; actual U {factU}, C {factC}, labels {factLabels}, R0 {creation.Coverage}"
                + (creation.Regressed ? " - mismatch (plan-regress)" : string.Empty) + "."),
        ];
        if (creation.Lost.Length > 0)
        {
            log.Add((true, $"Placement: R0 lost after NewDimension {creation.Lost.Length} of {creation.Total}:{Block(creation.LostDetails)}"));
        }

        if (creation.OnlyForecast.Length + creation.OnlyFact.Length > 0)
        {
            log.Add((false, $"Placement C: forecast only {creation.OnlyForecast.Length} - {string.Join(", ", creation.OnlyForecast.Take(10))}; actual only {creation.OnlyFact.Length} - {string.Join(", ", creation.OnlyFact.Take(10))}."));
            log.Add((false, $"Placement C, labels (along/across from segment middle, mm):{Block(creation.ConflictLabels)}"));
        }

        if (creation.ChainCounts.Length > 0)
        {
            log.Add((false, $"Placement, labels per chain (forecast->actual): {string.Join(", ", creation.ChainCounts)}."));
        }

        if (creation.InputDifferences.Count > 0)
        {
            log.Add((false, $"Placement, layout inputs differ forecast/actual for {creation.InputDifferences.Count} labels (first in forecast order):{Block(creation.InputDifferences.Lines)}"));
        }

        if (creation.PlacementDifferences.Count > 0)
        {
            log.Add((false, $"Placement, positions differ forecast/actual for {creation.PlacementDifferences.Count} labels (first in forecast order):{Block(creation.PlacementDifferences.Lines)}"));
        }

        if (creation.OnlyPlanned.Length > 0)
        {
            log.Add((false, $"Placement, label placed only in forecast - what crosses its forecast frame in the actual layout:{Block(creation.OnlyPlanned)}"));
        }

        return log;
    }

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
        return new ApplyCheck(actual.U, actual.C, actual.Unread, regressed);
    }

    internal static Measurements VerifyMeasurements(ChainFact[] expected, ChainFact[] actual, int unread, TraceIds? traceIds = null)
    {
        int faces = 0, segments = 0, crossings = 0;
        WitnessFact[][] positions = [.. actual.Select(static chain => chain.Witnesses.OrderBy(static witness => witness.AlongMm).ToArray())];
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
        PlanMeasure[] lost = FindLostMeasurements(expected, actual, traceIds);
        return new Measurements(lost, exactLost, unread) { DuplicateFaces = faces, DuplicateSegments = segments, X = crossings,
            HasNewDuplicates = segments > 0 && FaceDuplicates.HasNewSegments(expected, actual, traceIds) };
    }

    private static PlanMeasure[] FindLostMeasurements(ChainFact[] expected, ChainFact[] actual, TraceIds? traceIds = null)
    {
        var lost = new HashSet<PlanMeasure>();
        HashSet<PlanMeasure>?[]? candidateMeasures = null;
        foreach (ChainFact source in expected)
        {
            WitnessFact[] supports = [.. source.Witnesses.OrderBy(static witness => witness.AlongMm)];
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
                    int match = FaceDuplicates.FindMatch(supports, i, accepted);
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
                    if (!HasExactMeasureOnNeighborOrDescendant(source, measure, actual, traceIds, ref candidateMeasures))
                    {
                        _ = lost.Add(measure);
                    }
                }
            }
        }

        return [.. lost.OrderBy(static measure => !measure.Horizontal).ThenBy(static measure => measure.AlongA).ThenBy(static measure => measure.HostA).ThenBy(static measure => measure.AlongB)];
    }

    // Covers exact adjacent segments when FaceDuplicates.FindMatch pairs a Grid witness with a nearby stronger wall,
    // and keeps measurements carried by own/merged descendants even outside the neighbor perp range.
    private static bool HasExactMeasureOnNeighborOrDescendant(
        ChainFact source,
        PlanMeasure measure,
        ChainFact[] actual,
        TraceIds? traceIds,
        ref HashSet<PlanMeasure>?[]? candidateMeasures)
    {
        for (int index = 0; index < actual.Length; index++)
        {
            ChainFact candidate = actual[index];
            bool sameOrDescendant = source.TraceId != 0
                && (candidate.TraceId == source.TraceId || (traceIds is not null && traceIds.DescendsFrom(candidate.TraceId, source.TraceId)));
            if (!sameOrDescendant && !DimensionAnalysis.AreNeighboringChains(source, candidate))
            {
                continue;
            }

            candidateMeasures ??= new HashSet<PlanMeasure>?[actual.Length];
            HashSet<PlanMeasure> measures = candidateMeasures[index] ??= PlanCoverage.CollectMeasuredPairs([candidate]);
            if (measures.Contains(measure))
            {
                return true;
            }
        }

        return false;
    }
}

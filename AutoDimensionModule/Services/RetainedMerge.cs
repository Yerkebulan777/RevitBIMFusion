using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Retained merge: two lines whose faces are already selected become one. Shared by shared-face merge (12) and the final collinear merge.
// Each stage keeps its pair order, axis choice, builder and extra gates; the module checks a built line and commits the swap.
internal static class RetainedMerge
{
    // The built line checked against its parents and rescored on the merged faces. Why is set, and Line is null, when the merge is refused.
    internal static (DimLine? Line, ChainFact? Fact, string? Why) Evaluate(
        DimensionRunContext context, DimLine built, PreparedDimensionReferences references, ChainFact[] parents, DimLine[] neighbours,
        Stage12FaceSelection? selection = null)
    {
        HashSet<long>? droppedAuxiliaryHosts = null;
        if (selection is not null)
        {
            built = built.WithoutFarAuxiliaryWalls(context.Scoring.Own);
            List<PlanLineDimensioner.PickedFace> kept = [.. references.Faces.Where(face => IsKeptAuxiliaryFace(face, built, context.Scoring.Own))];
            if (kept.Count < references.Faces.Count)
            {
                droppedAuxiliaryHosts = [.. references.Faces.Where(face => !IsKeptAuxiliaryFace(face, built, context.Scoring.Own)).Select(static face => face.HostId)];
                references = references with { Faces = kept };
            }
        }

        DimLine joined = built with { ReferenceMiss = references.Miss };
        if (DimensionChainRequests.CreateRetainedChainFact(context, joined, references) is not ChainFact fact)
        {
            return (null, null, "short geometry");
        }

        if (selection is not null && selection.Select(fact, parents[0], parents[1]))
        {
            fact = fact with { Witnesses = [.. fact.Witnesses.Where(w => selection.Keeps(w.ReferenceKey))] };
            references = references with { Faces = [.. references.Faces.Where(f => selection.Keeps(f.StableKey))] };
        }

        if (DimensionAnalysis.HasNearWitnesses(fact, DimensionThresholds.FacePickMm))
        {
            return (null, null, "faces closer than FacePickMm");
        }

        ChainFact[] effectiveParents = droppedAuxiliaryHosts is { Count: > 0 }
            ? [.. parents.Select(parent => parent with { Witnesses = [.. parent.Witnesses.Where(w => !droppedAuxiliaryHosts.Contains(w.HostId))] })]
            : parents;

        if (selection is { Changed: true })
        {
            effectiveParents = [.. effectiveParents.Select(selection.Replace)];
        }

        if (!PreservesFinalMeasurements(effectiveParents, fact, out PlanMeasure[] lost))
        {
            return (null, null, $"required aggregate or segment would disappear: {string.Join(", ", lost.AsEnumerable())}");
        }

        DimLine scored = DimensionChainRequests.ScoreRetainedSource(context, joined, references.Faces, neighbours);
        if (selection is not null && RoomMergePair.GetMeasuredSegmentRejection(scored, context.Scoring.Own) is string miss)
        {
            return (null, null, miss);
        }

        return (scored, fact, null);
    }

    internal static bool IsKeptAuxiliaryFace(
        PlanLineDimensioner.PickedFace face, DimLine line, ILookup<long, PlanWallAxes.Axis> own)
        => face.Host == WitnessHost.Grid
            || !PlanWallAxes.IsFarAuxiliaryHost(own, face.HostId, line);

    internal static bool PreservesFinalMeasurements(ChainFact[] parents, ChainFact joined)
        => PreservesFinalMeasurements(parents, joined, out _);

    internal static bool PreservesFinalMeasurements(ChainFact[] parents, ChainFact joined, out PlanMeasure[] lost)
    {
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(parents);
        HashSet<PlanMeasure> actual = PlanCoverage.CollectMeasuredPairs([joined]);
        lost = PlanCoverage.FindLostMeasures(required, actual);
        return lost.Length == 0;
    }

    // Replaces the two parents with the merged line: records both parents on its TraceId, keeps the removed face keys of both, journals one line.
    // leftIndex < rightIndex: removing the right one first keeps the left index valid.
    internal static DimLine Commit(DimensionRunContext context, List<DimLine> lines, int leftIndex, int rightIndex, DimLine merged, string section, Func<DimLine, string> describe)
    {
        DimLine left = lines[leftIndex];
        DimLine right = lines[rightIndex];
        DimLine joined = merged with
        {
            TraceId = context.Scoring.TraceIds.Allocate(left.TraceId, right.TraceId),
            RemovedReferenceKeys = [.. left.RemovedReferenceKeys.Union(right.RemovedReferenceKeys, StringComparer.Ordinal)],
        };
        DimLineJournal.LogStageMessage(section, describe(joined));
        lines.RemoveAt(rightIndex);
        lines.RemoveAt(leftIndex);
        lines.Add(joined);
        return joined;
    }
}

// One trial axis. Only substitutions from the accepted axis participate in the stage-12 audit.
internal sealed class Stage12FaceSelection
{
    private readonly Dictionary<string, (WitnessFact Dropped, WitnessFact Kept)> _replacements = new(StringComparer.Ordinal);
    private double _axisMm;

    internal bool Changed => _replacements.Count != 0;
    internal bool Keeps(string key) => !_replacements.ContainsKey(key);

    internal bool Select(ChainFact trial, ChainFact first, ChainFact second)
    {
        _axisMm = trial.PerpMm;
        var ordered = trial.Witnesses.OrderBy(w => w.AlongMm).ToArray();
        var candidates = new List<(WitnessFact Left, WitnessFact Right)>();
        for (int i = 0; i < ordered.Length; i++)
        {
            WitnessFact a = ordered[i];
            for (int j = i + 1; j < ordered.Length; j++)
            {
                WitnessFact b = ordered[j];
                double gap = b.AlongMm - a.AlongMm;
                if (!FaceDuplicateRule.IsGeometric(gap))
                {
                    break;
                }

                // Never collapse a measured interval of a parent, including a shared endpoint.
                if (SharesParent(first, a, b) || SharesParent(second, a, b)
                    || (a.HostId != 0 && a.HostId == b.HostId && DimensionThresholds.IsWallSideGap(gap, Math.Max(a.ThicknessMm, b.ThicknessMm))))
                {
                    continue;
                }

                candidates.Add((a, b));
            }
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        // Match one-to-one, so two ends of a short segment cannot acquire the same support.
        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (a, b) in candidates.OrderBy(pair => pair.Right.AlongMm - pair.Left.AlongMm))
        {
            if (matched.Contains(a.ReferenceKey) || matched.Contains(b.ReferenceKey))
            {
                continue;
            }

            matched.Add(a.ReferenceKey);
            matched.Add(b.ReferenceKey);
            int comparison = Distance(a).CompareTo(Distance(b));
            bool keepA = comparison < 0 || (comparison == 0 && string.CompareOrdinal(a.ReferenceKey, b.ReferenceKey) < 0);
            var (dropped, kept) = keepA ? (b, a) : (a, b);
            _replacements.Add(dropped.ReferenceKey, (dropped, kept));
        }

        return Changed;

        static bool SharesParent(ChainFact parent, WitnessFact a, WitnessFact b)
            => parent.Witnesses.Any(w => w.ReferenceKey == a.ReferenceKey)
                && parent.Witnesses.Any(w => w.ReferenceKey == b.ReferenceKey);
    }

    private double Distance(WitnessFact w) => Math.Max(0, Math.Max(w.PerpMinMm - _axisMm, _axisMm - w.PerpMaxMm));

    internal string Describe() => string.Join(", ", _replacements.Values.Select(pair =>
        FormattableString.Invariant($"keep {FaceKeepRules.FormatWitness(pair.Kept)} ({Distance(pair.Kept):0.#} mm) over {FaceKeepRules.FormatWitness(pair.Dropped)} ({Distance(pair.Dropped):0.#} mm)")));

    internal ChainFact Replace(ChainFact parent) => parent with
    {
        Witnesses = [.. parent.Witnesses.Select(w => _replacements.TryGetValue(w.ReferenceKey, out var pair) ? pair.Kept : w)],
    };
}

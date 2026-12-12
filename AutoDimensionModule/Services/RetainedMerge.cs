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
        bool pruneFarAuxiliary = false)
    {
        HashSet<long>? droppedAuxiliaryHosts = null;
        if (pruneFarAuxiliary)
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

        if (DimensionAnalysis.HasNearWitnesses(fact, DimensionThresholds.FacePickMm))
        {
            return (null, null, "faces closer than FacePickMm");
        }

        ChainFact[] effectiveParents = droppedAuxiliaryHosts is { Count: > 0 }
            ? [.. parents.Select(parent => parent with { Witnesses = [.. parent.Witnesses.Where(w => !droppedAuxiliaryHosts.Contains(w.HostId))] })]
            : parents;

        return PreservesFinalMeasurements(effectiveParents, fact, out PlanMeasure[] lost)
            ? (DimensionChainRequests.ScoreRetainedSource(context, joined, references.Faces, neighbours), fact, null)
            : (null, null, $"required aggregate or segment would disappear: {string.Join(", ", lost.AsEnumerable())}");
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

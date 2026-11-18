using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>Stage 10 (<see cref="DimStep.DupRef"/>): reference faces per line and whole-line duplicate removal.</summary>
internal static class DuplicateLineSelection
{
    private sealed record CollectedReferences(
        DimensionReferenceSelection.Input Input,
        List<PlanLineDimensioner.FaceCandidate> Faces);

    private sealed record RescoreInput(
        DimensionReferenceSelection.LineDecision[] Decisions,
        FaceTable Faces,
        DimLineContext Context);

    /// <summary>Prepares references, removes duplicate room lines when <paramref name="filterEnabled"/>, recalculates winners, logs and takes the stage snapshot.</summary>
    internal static RunLines Select(
        View view,
        RunLines input,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        FaceTable faces,
        bool filterEnabled,
        DimLineContext context)
    {
        List<DimLine> rooms = input.Rooms;
        List<DimLine> perimeter = input.Perimeter;
        // Refresh Crowding and LineCrossings against the combined set entering stage 10; perimeter lines do not enter duplicate selection.
        List<DimLine> scored = context.RefreshCrowding([.. rooms, .. perimeter]);
        List<DimLine> scoredRooms = [.. scored.Take(rooms.Count)];
        List<DimLine> scoredPerimeter = [.. scored.Skip(rooms.Count)];
        LogInput(scoredRooms.Count, scoredPerimeter.Count, filterEnabled);
        DimensionReferenceSelection.Batch selection = Evaluate(
            view, scoredRooms, [], cache, hosts, run, faces, filterEnabled, context.Own);
        DimLine[] lines = [.. selection.Lines.Select(static item => item.Line)];
        if (filterEnabled)
        {
            (lines, scoredPerimeter) = RescoreWinnersAndCrowding(lines, scoredPerimeter, new RescoreInput(selection.Lines, faces, context));
        }

        for (int i = 0; i < lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            if (decision.References.ExcludedFaces.Length > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: excluded face candidates " + decision.References.ExcludedFaces.Length);
            }

            LogDecision(lines, i, decision, filterEnabled);
        }

        LogUnpairedHoles(lines, selection.Lines, faces, filterEnabled);

        List<DimLine> survivingRooms = [.. Enumerable.Range(0, lines.Length)
            .Where(i => !filterEnabled || selection.Lines[i].Removal is null)
            .Select(i => lines[i])];
        DimLineJournal.CaptureSnapshot(DimLineStyles.DupRef, survivingRooms, scoredPerimeter);
        return new RunLines(survivingRooms, scoredPerimeter);
    }

    private static (DimLine[] Lines, List<DimLine> Perimeter) RescoreWinnersAndCrowding(DimLine[] lines, List<DimLine> perimeter, RescoreInput input)
    {
        bool changed = false;
        var survivingIndices = new List<int>(lines.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            if (input.Decisions[i].Removal is not null)
            {
                changed = true;
                continue;
            }

            if (input.Decisions[i].AdoptedFromDuplicate)
            {
                // Boundary sources change votes and ids only, never ReferenceKeys: the faces resolve from the line as it stands.
                lines[i] = input.Context.ScoreWithKnownFaces(
                    lines[i],
                    [.. input.Faces.Resolve(lines[i].ReferenceKeys).Select(static face => face.ToMeasurementFace())],
                    resolveBoundarySources: true);
                changed = true;
            }

            survivingIndices.Add(i);
        }

        if (!changed)
        {
            return (lines, perimeter);
        }

        List<DimLine> combined = [.. survivingIndices.Select(i => lines[i]), .. perimeter];
        List<DimLine> refreshed = input.Context.RefreshCrowding(combined);
        for (int k = 0; k < survivingIndices.Count; k++)
        {
            lines[survivingIndices[k]] = refreshed[k];
        }

        return (lines, [.. refreshed.Skip(survivingIndices.Count)]);
    }

    /// <summary>Fills <paramref name="faces"/> for lines created after stage 10 (merged lines); removes and logs nothing.</summary>
    internal static RunLines PrepareReferences(
        View view,
        RunLines input,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        FaceTable faces)
    {
        DimensionReferenceSelection.Batch selection = Evaluate(view, input.Rooms, input.Perimeter, cache, hosts, run, faces, filterEnabled: false, selectDuplicates: false);
        return new RunLines(selection.Rooms, selection.Perimeter);
    }

    private static DimensionReferenceSelection.Batch Evaluate(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        FaceTable faces,
        bool filterEnabled,
        ILookup<long, PlanWallAxes.Axis>? ownWalls = null,
        bool selectDuplicates = true)
    {
        CollectedReferences[] collected = CollectCandidates(view, [.. rooms, .. perimeter], cache, hosts, run);
        DimensionReferenceSelection.Input[] inputs = [.. collected.Select(static item => item.Input)];
        DimensionReferenceSelection.Batch selection = DimensionReferenceSelection.SelectLinesAndReferences(inputs, rooms.Count, filterEnabled, selectDuplicates, ownWalls);
        for (int i = 0; i < selection.Lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            foreach (int index in decision.References.Selected.Faces)
            {
                faces.Add(collected[i].Faces[index].Face);
            }

            foreach ((int sourceLine, int faceIndex) in decision.TransferredFaces)
            {
                faces.Add(collected[sourceLine].Faces[faceIndex].Face);
            }
        }

        return selection;
    }

    private static CollectedReferences[] CollectCandidates(
        View view, DimLine[] lines, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts, PlanViewRun run)
    {
        var collected = new CollectedReferences[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            DimLine line = lines[i];
            IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
            using Line? segment = run.CreateLine(line);
            var miss = new Dictionary<long, string>();
            List<PlanLineDimensioner.FaceCandidate> all = segment is null
                ? []
                : PlanLineDimensioner.CollectCandidates(view, segment, [.. bound], cache, miss);
            HashSet<long> crossingIds = segment is null ? [] : hosts.CollectCrossingHostIds(segment);
            var faces = new DimensionReferenceSelection.Face[all.Count];
            for (int index = 0; index < all.Count; index++)
            {
                PlanLineDimensioner.FaceCandidate face = all[index];
                string key = cache.GetStableReferenceKey(face.Face.Reference, view.Document);
                all[index] = face with { Face = face.Face with { StableKey = key } };
                bool crosses = crossingIds.Contains(face.Face.HostId);
                XYZ center = VectorHelper.CalculateCentroid(face.Face.Corners);
                faces[index] = new DimensionReferenceSelection.Face(key, face.RawId, face.Pick, crosses)
                {
                    AlongMm = UnitManager.FootToMm((center - segment!.GetEndPoint(0)).DotProduct(segment.Direction)),
                    Center = center,
                    Host = face.Face.Host,
                };
            }

            var input = new DimensionReferenceSelection.Input(line, bound, faces) { Miss = miss };
            collected[i] = new CollectedReferences(input, all);
        }

        return collected;
    }

    // Lines removed before stage 10 never reach its selection; their ids are in the previous stage's snapshot.
    private static void LogInput(int roomCount, int perimeterCount, bool filterEnabled)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.DupRef))
        {
            return;
        }

        DimLineJournal.LogStageMessage(DimLineStyles.DupRef,
            "input rooms " + roomCount + ", perimeter " + perimeterCount + " (excluded), filter " + (filterEnabled ? "on" : "off"));
    }

    // Parallel RoomHole lines within the neighbour distance that did not become partners: short overlap, or the faces differ.
    private static void LogUnpairedHoles(
        IReadOnlyList<DimLine> inputLines,
        DimensionReferenceSelection.LineDecision[] decisions,
        FaceTable faces,
        bool filterEnabled)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.DupRef))
        {
            return;
        }

        List<(DimLine Line, IReadOnlyList<int> Partners)> holes = [];
        for (int i = 0; i < inputLines.Count; i++)
        {
            if (inputLines[i].Weight == BoundaryWeight.RoomHole && (!filterEnabled || decisions[i].Removal is null))
            {
                holes.Add((inputLines[i], decisions[i].Line.DuplicateWith));
            }
        }

        for (int i = 0; i < holes.Count; i++)
        {
            for (int j = i + 1; j < holes.Count; j++)
            {
                DimLine first = holes[i].Line;
                DimLine second = holes[j].Line;
                if (holes[i].Partners.Contains(second.TraceId)
                    || !SegmentMergePredicate.AreParallel(first.Direction, second.Direction, DimensionAnalysis.ParallelSin))
                {
                    continue;
                }

                var projected = second.ProjectInto(first);
                double perpMm = UnitManager.FootToMm(Math.Abs(first.PerpOffset - projected.PerpOffset));
                double overlap = Math.Min(first.AlongMax, projected.AlongMax) - Math.Max(first.AlongMin, projected.AlongMin);
                double maxPerpMm = DimensionAnalysis.MaxCandidatePerpMm(DimensionAnalysis.ShareRoom(first, second));
                if (perpMm > maxPerpMm + DuplicateLineFilter.MmEpsilon || overlap <= 0)
                {
                    continue;
                }

                string reason = !DuplicateLineFilter.HasMinimumOverlap(overlap, first, second)
                    ? "overlap " + DimLineScore.FormatValue(UnitManager.FootToMm(overlap)) + "<" + DimLineScore.FormatValue(DuplicateLineFilter.MinOverlapMm(first, second))
                    : "faces differ " + DescribeFaces(faces, first, first.Direction) + " | " + DescribeFaces(faces, second, first.Direction);
                DimLineJournal.LogStageMessage(DimLineStyles.DupRef,
                    "#" + first.TraceId + " #" + second.TraceId + " holes not paired: perp " + DimLineScore.FormatValue(perpMm) + ", " + reason);
            }
        }
    }

    // Selected non-grid faces as host@position along the first line's axis (absolute mm), so two lines can be compared by eye.
    private static string DescribeFaces(FaceTable faces, DimLine line, XYZ axis)
    {
        string text = string.Join(" ", faces.Resolve(line.ReferenceKeys)
            .Where(static face => face.Host != WitnessHost.Grid)
            .Select(face => face.HostId + "@"
                + Math.Round(UnitManager.FootToMm(VectorHelper.CalculateCentroid(face.Corners).DotProduct(axis)))));
        return text.Length > 0 ? text : "-";
    }

    // One row per notable line, so it can be followed through stage 10: removed with the reason and winners, or kept without any references.
    private static void LogDecision(DimLine[] lines, int index, DimensionReferenceSelection.LineDecision decision, bool filterEnabled)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.DupRef))
        {
            return;
        }

        DimLine line = lines[index];
        bool removed = filterEnabled && decision.Removal is not null;
        // Kept lines with references are visible in the snapshot dup rows; per-face miss codes are ubiquitous and stay out of the log.
        bool referenceless = decision.References.Selected.Faces.Count == 0 && decision.TransferredFaces.Count == 0;
        if (!removed && !referenceless)
        {
            return;
        }

        string state = removed
            ? "removed " + (decision.Removal!.Value.Similar ? "similar" : decision.Removal.Value.SameFaces ? "same faces" : "covered")
            : "kept";
        string total = "L=" + DimLineScore.FormatValue(line.Score!.Value.Total);
        // Lost faces of kept hosts (face-…) are long and belong to the final dimension row only.
        string[] reasons = [.. decision.Miss.Values.Where(static reason => !reason.StartsWith(DimensionReferenceSelection.PartialMissPrefix, StringComparison.Ordinal)).Distinct()];
        string miss = reasons.Length == 0 ? string.Empty : " miss " + string.Join("; ", reasons);
        string winners = removed
            ? " by " + string.Join(" ", decision.Removal!.Value.CoveringLines.Select(other => "#" + lines[other].TraceId))
            : " no references";
        DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + line.TraceId + " " + state + " " + total + miss + winners);
    }
}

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
        Dictionary<int, PreparedDimensionReferences> Prepared,
        DimLineContext Context);

    /// <summary>Prepares references, removes duplicate room lines when <paramref name="filterEnabled"/>, recalculates winners, logs and takes the stage snapshot.</summary>
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) Select(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        Dictionary<int, PreparedDimensionReferences> prepared,
        bool filterEnabled,
        DimLineContext context)
    {
        // Refresh Crowding and LineCrossings against the combined set entering stage 10; perimeter lines do not enter duplicate selection.
        List<DimLine> scored = DimLineCrowding.RecalculateCrowdingAndCrossings([.. rooms, .. perimeter], context.GapObstacles);
        List<DimLine> scoredRooms = [.. scored.Take(rooms.Count)];
        List<DimLine> scoredPerimeter = [.. scored.Skip(rooms.Count)];
        LogInput(scoredRooms, scoredPerimeter.Count, filterEnabled);
        DimensionReferenceSelection.Batch selection = Evaluate(
            view, scoredRooms, [], cache, hosts, run, prepared, filterEnabled, context.Own);
        DimLine[] lines = [.. selection.Lines.Select(static item => item.Line)];
        if (filterEnabled)
        {
            (lines, scoredPerimeter) = RescoreWinnersAndCrowding(lines, scoredPerimeter, new RescoreInput(selection.Lines, prepared, context));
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

        LogUnpairedHoles(lines, selection.Lines, prepared, filterEnabled);

        List<DimLine> survivingRooms = [.. Enumerable.Range(0, lines.Length)
            .Where(i => !filterEnabled || selection.Lines[i].Removal is null)
            .Select(i => lines[i])];
        DimLineJournal.CaptureSnapshot(DimLineStyles.DupRef, survivingRooms, scoredPerimeter);
        return (survivingRooms, scoredPerimeter);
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
                DimLine weighted = input.Context.ResolveBoundarySources(lines[i]);
                DimLine axis = input.Context.WithWallAxisGap(weighted);
                DimLine measured = input.Context.References.MeasureAndScoreLine(axis, input.Prepared[weighted.TraceId].Faces);
                lines[i] = input.Context.CompleteMeasuredScore(measured);
                changed = true;
            }

            survivingIndices.Add(i);
        }

        if (!changed)
        {
            return (lines, perimeter);
        }

        List<DimLine> combined = [.. survivingIndices.Select(i => lines[i]), .. perimeter];
        List<DimLine> refreshed = DimLineCrowding.RecalculateCrowdingAndCrossings(combined, input.Context.GapObstacles);
        for (int k = 0; k < survivingIndices.Count; k++)
        {
            lines[survivingIndices[k]] = refreshed[k];
        }

        return (lines, [.. refreshed.Skip(survivingIndices.Count)]);
    }

    /// <summary>Fills <paramref name="prepared"/> for lines created after stage 10 (merged lines); removes and logs nothing.</summary>
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) PrepareReferences(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        Dictionary<int, PreparedDimensionReferences> prepared)
    {
        DimensionReferenceSelection.Batch selection = Evaluate(view, rooms, perimeter, cache, hosts, run, prepared, filterEnabled: false, selectDuplicates: false);
        return (selection.Rooms, selection.Perimeter);
    }

    private static DimensionReferenceSelection.Batch Evaluate(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        Dictionary<int, PreparedDimensionReferences> prepared,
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
            List<PlanLineDimensioner.PickedFace> selected =
            [
                .. decision.References.Selected.Faces.Select(index => collected[i].Faces[index].Face),
                .. decision.TransferredFaces.Select(pair => collected[pair.SourceLine].Faces[pair.FaceIndex].Face),
            ];
            prepared[decision.Line.TraceId] = new PreparedDimensionReferences(selected, decision.Miss);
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

    // Input of stage 10: lines that were not listed here were removed before stage 10 and never reached its selection.
    private static void LogInput(IReadOnlyList<DimLine> rooms, int perimeterCount, bool filterEnabled)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.DupRef))
        {
            return;
        }

        string ids = string.Join(" ", rooms.Select(static line => "#" + line.TraceId));
        DimLineJournal.LogStageMessage(DimLineStyles.DupRef,
            "input rooms " + rooms.Count + ", perimeter " + perimeterCount + " (excluded), filter " + (filterEnabled ? "on" : "off") + ": " + ids);
    }

    // Parallel RoomHole lines within the neighbour distance that did not become partners: short overlap, or the faces differ.
    private static void LogUnpairedHoles(
        IReadOnlyList<DimLine> inputLines,
        DimensionReferenceSelection.LineDecision[] decisions,
        Dictionary<int, PreparedDimensionReferences> prepared,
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
                if (perpMm > DimensionAnalysis.AdjacentPerpMm + DuplicateLineFilter.MmEpsilon || overlap <= 0)
                {
                    continue;
                }

                string reason = !DuplicateLineFilter.HasMinimumOverlap(overlap, first, second)
                    ? "overlap " + DimLineScore.FormatValue(UnitManager.FootToMm(overlap)) + "<" + DimLineScore.FormatValue(DuplicateLineFilter.MinOverlapMm(first, second))
                    : "faces differ " + DescribeFaces(prepared, first, first.Direction) + " | " + DescribeFaces(prepared, second, first.Direction);
                DimLineJournal.LogStageMessage(DimLineStyles.DupRef,
                    "#" + first.TraceId + " #" + second.TraceId + " holes not paired: perp " + DimLineScore.FormatValue(perpMm) + ", " + reason);
            }
        }
    }

    // Selected non-grid faces as host@position along the first line's axis (absolute mm), so two lines can be compared by eye.
    private static string DescribeFaces(Dictionary<int, PreparedDimensionReferences> prepared, DimLine line, XYZ axis)
    {
        if (!prepared.TryGetValue(line.TraceId, out PreparedDimensionReferences? refs))
        {
            return "-";
        }

        string text = string.Join(" ", refs.Faces
            .Where(static face => face.Host != WitnessHost.Grid)
            .Select(face => face.HostId + "@"
                + Math.Round(UnitManager.FootToMm(VectorHelper.CalculateCentroid(face.Corners).DotProduct(axis)))));
        return text.Length > 0 ? text : "-";
    }

    // One row per line, so a line can be followed through stage 10: kept or removed, with the reason and its winners.
    private static void LogDecision(DimLine[] lines, int index, DimensionReferenceSelection.LineDecision decision, bool filterEnabled)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.DupRef))
        {
            return;
        }

        DimLine line = lines[index];
        bool removed = filterEnabled && decision.Removal is not null;
        // Kept lines are logged only when something needs a look: duplicates or unmatched faces.
        if (!removed && line.DuplicateFaces == 0 && decision.Miss.Count == 0)
        {
            return;
        }

        string state = removed
            ? "removed " + (decision.Removal!.Value.Similar ? "similar" : decision.Removal.Value.SameFaces ? "same faces" : "covered")
            : "kept";
        string total = "L=" + DimLineScore.FormatValue(line.Score!.Value.Total);
        string miss = decision.Miss.Count == 0 ? string.Empty : " miss " + string.Join("; ", decision.Miss.Values.Distinct());
        string winners = removed
            ? " by " + string.Join(" ", decision.Removal!.Value.CoveringLines.Select(other => "#" + lines[other].TraceId))
            : string.Empty;
        DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + line.TraceId + " " + state + " " + total + miss + winners);
    }
}

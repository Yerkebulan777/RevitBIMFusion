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

    /// <summary>Prepares references, removes duplicate lines when <paramref name="filterEnabled"/>, logs and takes the stage snapshot.</summary>
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) Select(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache,
        PlanHostSnapshot hosts,
        PlanViewRun run,
        Dictionary<int, PreparedDimensionReferences> prepared,
        bool filterEnabled,
        IReadOnlyList<PlanWallAxes.Axis> gapWalls)
    {
        // Stage 09 sets Crowding only in rooms with a pair pass; every line must compete on the same terms here.
        List<DimLine> scored = DimLineCrowding.RecalculateCrowdingAndCrossings([.. rooms, .. perimeter], gapWalls);
        DimensionReferenceSelection.Batch selection = Evaluate(
            view, [.. scored.Take(rooms.Count)], [.. scored.Skip(rooms.Count)], cache, hosts, run, prepared, filterEnabled, gapWalls);
        DimLine[] lines = [.. selection.Lines.Select(static item => item.Line)];
        for (int i = 0; i < lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            if (decision.References.ExcludedFaces.Length > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + lines[i].TraceId + " crossing: excluded face candidates " + decision.References.ExcludedFaces.Length);
            }

            if (filterEnabled && decision.Removal is DuplicateLineFilter.Removal removal)
            {
                LogRemoval(lines, i, removal);
            }
        }

        DimLineJournal.CaptureSnapshot(DimLineStyles.DupRef, selection.Rooms, selection.Perimeter);
        return (selection.Rooms, selection.Perimeter);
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
        IReadOnlyList<PlanWallAxes.Axis>? gapWalls = null,
        bool selectDuplicates = true)
    {
        CollectedReferences[] collected = CollectCandidates(view, [.. rooms, .. perimeter], cache, hosts, run);
        DimensionReferenceSelection.Input[] inputs = [.. collected.Select(static item => item.Input)];
        ILookup<long, PlanWallAxes.Axis>? wallAxes = gapWalls?.Where(static w => w.HostId != 0).ToLookup(static w => w.HostId);
        DimensionReferenceSelection.Batch selection = DimensionReferenceSelection.SelectLinesAndReferences(inputs, rooms.Count, filterEnabled, selectDuplicates, wallAxes);
        for (int i = 0; i < selection.Lines.Length; i++)
        {
            DimensionReferenceSelection.LineDecision decision = selection.Lines[i];
            List<PlanLineDimensioner.PickedFace> selected = [.. decision.References.Selected.Faces.Select(index => collected[i].Faces[index].Face)];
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

    private static void LogRemoval(DimLine[] lines, int index, DuplicateLineFilter.Removal removal)
    {
        if (!DimLineJournal.IsDebugEnabled(DimStep.DupRef))
        {
            return;
        }

        string reason = removal.Similar ? "similar line, winner takes its faces"
            : removal.SameFaces ? "same faces, lower total score" : "fewer faces covered by parts of several lines";
        string total = DimLineScore.FormatValue(lines[index].Score!.Value.Total);
        string covering = string.Join("; ", removal.CoveringLines.Select(DescribeCoveringLine));
        DimLineJournal.LogStageMessage(DimLineStyles.DupRef, "#" + lines[index].TraceId + " remove: " + reason + " L=" + total + "; " + covering);

        string DescribeCoveringLine(int other)
        {
            string score = DimLineScore.FormatValue(lines[other].Score!.Value.Total);
            return "#" + lines[other].TraceId + " L=" + score;
        }
    }
}

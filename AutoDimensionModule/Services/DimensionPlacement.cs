using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal sealed record PreparedDimensionReferences(
    List<PlanLineDimensioner.PickedFace> Faces,
    Dictionary<long, string> Miss,
    bool UsesParallelFallback);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    DimensionType Type,
    TextLayoutChainAxes TextAxes,
    DimLine Source,
    PreparedDimensionReferences References);

internal sealed record DimensionPlacementResult(
    List<(DimLine Source, Dimension Dimension)> Created,
    DimLine[] Lines,
    IReadOnlyDictionary<long, (int Requested, int Accepted)> Grids,
    (int Tried, int Helped) GridRetries)
{
    internal bool Complete { get; init; } = true;
}

internal static class DimensionPlacement
{
    internal static DimensionPlacementResult CreateDimensionsInOrder(
        ViewPlan view,
        DimensionTextLayoutSession textLayout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "miss: gone=element gone, level=not on GenLevel, skip=not wall or grid, curtain=curtain wall, skew=grid not parallel/perpendicular, grid=grid off, z=face off CutZ, clip=projection off segment, coplanar=same plane, noface=no faces, near=hidden by nearby face (NearbyParallelFaceMm), ends=both ends, ledger=given to another chain");
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = PrepareRequestsAndFacts(textLayout, perimeterLines, roomLines, prepared, run);
        foreach (DimensionPlacementRequest request in requests.Where(static request => request.References.UsesParallelFallback))
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " parallel-fallback " + request.References.Faces.Count);
        }

        var ledger = new ReferenceLedger.Placement(facts);
        foreach ((int chain, int other, string verdict) in ReferenceLedger.DescribeChainCoverage(facts))
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + requests[chain].Source.TraceId + " ⊂ #" + requests[other].Source.TraceId + " ledger cover: " + verdict);
        }

        foreach (KeptDuplicate kept in ledger.DescribeKeptDuplicates())
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + requests[kept.Chain].Source.TraceId + " ledger kept duplicate " + ReferenceLedger.FormatWitness(facts[kept.Chain].Witnesses[kept.Witness])
                + " on both with #" + requests[kept.Other].Source.TraceId + ": own " + ReferenceLedger.Describe(kept.Own) + "; neighbor " + ReferenceLedger.Describe(kept.Neighbor));
        }

        var created = new List<(DimLine Source, Dimension Dimension)>();
        bool complete = true;
        var survivors = new DimLine?[requests.Count];
        var changed = new List<DimLine>();
        var grids = new SortedDictionary<long, (int Requested, int Accepted)>();
        (int Tried, int Helped) gridRetries = (0, 0);
        foreach (int index in ledger.Order)
        {
            DimensionPlacementRequest request = requests[index];
            PreparedDimensionReferences chainReferences = request.References;
            bool[] keep = ledger.GetRetainedReferences(index, out bool gridOnly);
            bool referencesChanged = keep.Any(static kept => !kept);
            LogReassignedReferences(requests, request.Source, keep, ledger.Owners[index], facts[index]);
            List<Reference> references = [.. chainReferences.Faces.Where((_, k) => keep[k]).Select(static face => face.Reference)];
            string miss = DescribeMissingReferences(chainReferences, keep);
            DimLine? source = TrimToRetainedReferences(request.Source, facts[index], keep);
            if (source is null)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + request.Source.TraceId + (gridOnly ? " ledger drop: only grids left, their pair is measured by another chain" : " ledger drop: no faces left") + miss);
                continue;
            }

            using Line? geometry = run.CreateLine(source);
            if (geometry is null)
            {
                continue;
            }

            bool extendStart = source.AlongMin == request.Source.AlongMin;
            bool extendEnd = source.AlongMax == request.Source.AlongMax;
            using Line dimensionLine = WithOverhang(geometry, extendStart, extendEnd);
            Dimension? made = PlanLineDimensioner.TryCreateDimension(view, dimensionLine, references, request.Type, source.TraceId, out bool? gridRetryHelped);
            if (gridRetryHelped is bool helped)
            {
                gridRetries = (gridRetries.Tried + 1, gridRetries.Helped + (helped ? 1 : 0));
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " grid element reference: " + (helped ? "helped" : "did not help"));
            }

            complete &= references.Count < 2 || made is not null;
            HashSet<ElementId> accepted = made is null ? [] : [.. made.References.Cast<Reference>().Select(static reference => reference.ElementId)];
            // С одной ссылкой размер в Revit не отправляется — ось не запрошена и не отвергнута.
            for (int k = 0; k < keep.Length && references.Count >= 2; k++)
            {
                if (keep[k] && chainReferences.Faces[k].Host == WitnessHost.Grid)
                {
                    long grid = chainReferences.Faces[k].HostId;
                    (int requested, int taken) = grids.TryGetValue(grid, out var count) ? count : (0, 0);
                    grids[grid] = (requested + 1, taken + (accepted.Contains(chainReferences.Faces[k].Reference.ElementId) ? 1 : 0));
                }
            }

            if (made is Dimension dimension)
            {
                ExistingLinearDimensionPolicy.MarkAsAutoDimension(dimension);
                bool[] landed = dimension.References.Size == references.Count ? keep : GetAcceptedReferences(view.Document, chainReferences.Faces, keep, dimension, accepted);
                bool referencesRejected = !landed.SequenceEqual(keep);
                referencesChanged |= referencesRejected;
                complete &= !referencesRejected;
                if (referencesRejected)
                {
                    DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " NewDimension rejected " + FormatWitnesses(facts[index], k => keep[k] && !landed[k]));
                }

                if (ledger.IsOwner(index))
                {
                    ledger.ConfirmAcceptedReferences(index, landed);
                }

                source = TrimToRetainedReferences(request.Source, facts[index], landed)!;
                textLayout.RegisterCreatedDimension(dimension, request.TextAxes, facts[index] with
                {
                    TraceId = request.Source.TraceId,
                    Witnesses = [.. facts[index].Witnesses.Where((_, k) => landed[k])],
                });
                created.Add((source, dimension));
                DimLineJournal.LogCreatedDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id), miss);
            }
            else if (request.Source.TraceId != 0)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " nodim" + miss);
            }

            survivors[index] = source;
            if (referencesChanged)
            {
                changed.Add(source);
            }
        }

        DimLineJournal.DrawReferences(view, changed, run);
        return new DimensionPlacementResult(created, [.. survivors.OfType<DimLine>()], grids, gridRetries) { Complete = complete };
    }

    internal static (List<DimensionPlacementRequest> Requests, ChainFact[] Facts) PrepareRequestsAndFacts(
        DimensionTextLayoutSession textLayout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        List<DimensionPlacementRequest> requests = BuildRequests(perimeterLines, roomLines, prepared, run);
        return (requests, [.. requests.Select((request, index) => CreateChainFact(textLayout, request, index))]);
    }

    private static List<DimensionPlacementRequest> BuildRequests(
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine line in perimeterLines.Concat(roomLines))
        {
            if (run.CreateLine(line) is not Line geometry)
            {
                continue;
            }

            PreparedDimensionReferences selected = prepared[line.TraceId];
            XYZ direction = geometry.Direction;
            requests.Add(new DimensionPlacementRequest(
                geometry,
                run.GetDimensionType(direction),
                new TextLayoutChainAxes(direction, line.ShiftNormal),
                line,
                selected));
        }

        return requests;
    }

    private static ChainFact CreateChainFact(DimensionTextLayoutSession textLayout, DimensionPlacementRequest request, int index)
    {
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. request.References.Faces.Select(face =>
        {
            WitnessFact fact = DimensionAnalysisCollector.CreateWitnessFact(face.Corners, along, normal, face.HostId, face.Host);
            string key = face.StableKey;
            return fact with
            {
                CrossesLine = request.Source.CrossingFaceReferences.Contains(key),
                IsCorner = request.Source.CornerFaceReferences.Contains(key),
            };
        })];
        LabelMetrics typeMetrics = textLayout.Metrics.GetForType(request.Type);
        List<LabelFact> labels = ReferenceLedger.BuildSegmentLabels(
            witnesses,
            chars => UnitManager.FootToMm(typeMetrics.WithVisibleTextWidth(new VisibleText(chars, Overridden: false)).Width),
            UnitManager.FootToMm(typeMetrics.Height));
        return new ChainFact(
            index,
            request.Source.IsPerimeter,
            along.X,
            along.Y,
            UnitManager.FootToMm(request.Line.Origin.DotProduct(normal)),
            witnesses,
            labels,
            request.Source.WallAxisGapMm,
            Room: string.Empty,
            RoomAreaM2: 0)
        {
            Weight = request.Source.Weight,
            RoomCount = request.Source.Rooms.Count,
        };
    }

    private static DimLine? TrimToRetainedReferences(DimLine source, ChainFact fact, bool[] keep)
    {
        bool reversed = source.Direction.X * fact.Dx + source.Direction.Y * fact.Dy < 0;
        double min = UnitManager.FootToMm(reversed ? -source.AlongMax : source.AlongMin);
        double max = UnitManager.FootToMm(reversed ? -source.AlongMin : source.AlongMax);
        if (ReferenceLedger.FindRetainedExtent(fact, keep, min, max) is not { } span)
        {
            return null;
        }

        double newMin = reversed ? -span.MaxMm : span.MinMm;
        double newMax = reversed ? -span.MinMm : span.MaxMm;
        double oldMin = reversed ? -max : min;
        double oldMax = reversed ? -min : max;
        double start = newMin == oldMin ? source.AlongMin : UnitManager.MmToFoot(newMin);
        double end = newMax == oldMax ? source.AlongMax : UnitManager.MmToFoot(newMax);
        return source with { AlongMin = start, AlongMax = end };
    }

    private static void LogReassignedReferences(IReadOnlyList<DimensionPlacementRequest> requests, DimLine source, bool[] keep, LedgerOwner?[] assignedOwners, ChainFact fact)
    {
        var owners = new SortedSet<int>();
        int given = 0;
        for (int k = 0; k < keep.Length; k++)
        {
            // Без владельца грань снята правилом «только оси» — она никому не отдана.
            if (!keep[k] && assignedOwners[k] is LedgerOwner owner)
            {
                owners.Add(requests[owner.Chain].Source.TraceId);
                given++;
            }
        }

        if (owners.Count > 0 && source.TraceId != 0)
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + source.TraceId + " ledger gave " + given + " to " + string.Join(" ", owners.Select(static id => "#" + id)));
        }

        if (source.TraceId != 0 && Enumerable.Range(0, keep.Length).Any(k => keep[k] && assignedOwners[k] is not null))
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + source.TraceId + " ledger returned (owner did not accept) " +
                FormatWitnesses(fact, k => keep[k] && assignedOwners[k] is not null, k => " ← #" + requests[assignedOwners[k]!.Value.Chain].Source.TraceId));
        }
    }

    private static string FormatWitnesses(ChainFact fact, Func<int, bool> pick, Func<int, string>? suffix = null) =>
        string.Join(", ", Enumerable.Range(0, fact.Witnesses.Count).Where(pick)
            .Select(k => fact.Witnesses[k].HostId + "@" + Math.Round(fact.Witnesses[k].AlongMm).ToString(CultureInfo.InvariantCulture) + (suffix?.Invoke(k) ?? string.Empty)));

    private static string DescribeMissingReferences(PreparedDimensionReferences prepared, bool[] keep)
    {
        var parts = new SortedDictionary<long, string>(prepared.Miss);
        var keptHosts = new HashSet<long>();
        for (int index = 0; index < prepared.Faces.Count; index++)
        {
            long hostId = prepared.Faces[index].HostId;
            if (hostId == 0)
            {
                continue;
            }

            if (keep[index])
            {
                _ = keptHosts.Add(hostId);
                _ = parts.Remove(hostId);
            }
            else if (!keptHosts.Contains(hostId) && !parts.ContainsKey(hostId))
            {
                parts[hostId] = "ledger";
            }
        }

        return parts.Count == 0
            ? string.Empty
            : " miss " + string.Join(" ", parts.Select(static pair => pair.Key + "=" + pair.Value));
    }

    private static bool[] GetAcceptedReferences(Document doc, List<PlanLineDimensioner.PickedFace> faces, bool[] keep, Dimension dimension, HashSet<ElementId> accepted)
    {
        HashSet<string> references = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
        return [.. faces.Select((face, k) => keep[k] && (references.Contains(face.StableKey) || (face.Host == WitnessHost.Grid && accepted.Contains(face.Reference.ElementId))))];
    }

    private static Line WithOverhang(Line line, bool extendStart, bool extendEnd)
    {
        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        XYZ overhangStart = extendStart ? startPoint - line.Direction * overhangFt : startPoint;
        XYZ overhangEnd = extendEnd ? endPoint + line.Direction * overhangFt : endPoint;
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}

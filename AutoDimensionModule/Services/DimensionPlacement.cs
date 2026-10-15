using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal sealed record PreparedDimensionReferences(
    List<PlanLineDimensioner.PickedFace> Faces,
    Dictionary<long, string> Miss,
    bool UsesParallelFallback);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    DimensionType Type,
    TextLayoutChainAxes Layout,
    Line DimensionLine,
    DimLine Source,
    PreparedDimensionReferences References);

// Create только TryCreateDimension. Транзакция, политика и раскладка — у координатора.
internal static class DimensionPlacement
{
    // Созданные размеры и их линии — для шага 14 Анализ.
    internal static List<(DimLine Source, Dimension Dimension)> CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        DimLineJournal.Note(DimLineJournal.Dimensions, "miss: gone=нет элемента, level=не на GenLevel, skip=не стена и не ось, curtain=витраж, skew=ось не ||/⊥, grid=ось мимо, z=грань мимо CutZ, clip=проекция мимо отрезка, coplanar=та же плоскость, noface=нет граней, near=задавлена соседней гранью (порог NearbyParallelFaceMm), ends=оба торца, ledger=отдана другой цепочке");
        List<DimensionPlacementRequest> requests = Build(perimeterLines, roomLines, prepared, run);
        ChainFact[] facts = [.. requests.Select((request, index) => Fact(view.Document, layout, request, index))];
        var ledger = new ReferenceLedger.Placement(facts);
        var created = new List<(DimLine Source, Dimension Dimension)>();
        foreach (int index in ledger.Order)
        {
            DimensionPlacementRequest request = requests[index];
            PreparedDimensionReferences placement = request.References;
            bool[] keep = ledger.Keep(index);
            NoteGiven(requests, request.Source, keep, ledger.Owners[index]);
            List<Reference> references = [.. placement.Faces.Where((_, k) => keep[k]).Select(static face => face.Reference)];
            string miss = MissText(placement, keep);
            if (PlanLineDimensioner.TryCreateDimension(view, request.DimensionLine, references, request.Type, request.Source.TraceId) is Dimension dimension)
            {
                if (ledger.IsOwner(index))
                {
                    ledger.Confirm(index, dimension.References.Size == references.Count
                        ? keep
                        : Landed(view.Document, placement.Faces, keep, dimension));
                }

                layout.Remember(dimension, request.Layout);
                created.Add((request.Source, dimension));
                DimLineJournal.NoteDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id), miss);
            }
            else if (request.Source.TraceId != 0)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " nodim" + miss);
            }
        }

        return created;
    }

    private static List<DimensionPlacementRequest> Build(
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine line in perimeterLines.Concat(roomLines))
        {
            if (run.ToLine(line) is not Line geometry)
            {
                continue;
            }

            PreparedDimensionReferences selected = prepared[line.TraceId];
            if (selected.UsesParallelFallback)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, "#" + line.TraceId + " parallel-fallback " + selected.Faces.Count);
            }

            XYZ direction = geometry.Direction;
            requests.Add(new DimensionPlacementRequest(
                geometry,
                run.TypeFor(direction),
                new TextLayoutChainAxes(direction, line.ShiftNormal),
                WithOverhang(geometry),
                line,
                selected));
        }

        return requests;
    }

    // DimensionId — индекс запроса: при равенстве уступает поздняя. Зазор спереди — WallAxisGapMm линии.
    private static ChainFact Fact(Document doc, DimensionTextLayoutSession layout, DimensionPlacementRequest request, int index)
    {
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. request.References.Faces.Select(face =>
        {
            WitnessFact fact = DimensionAnalysisCollector.Fact(face.Corners, along, normal, face.HostId, face.Host);
            string key = face.Reference.ConvertToStableRepresentation(doc);
            return fact with { CrossesLine = request.Source.CrossingFaceReferences.Contains(key) };
        })];
        LabelMetrics glyph = layout.Glyphs(request.Type);
        List<LabelFact> labels = ReferenceLedger.Labels(
            witnesses,
            chars => UnitManager.FootToMm(glyph.ForText(new VisibleText(chars, Overridden: false)).Width),
            UnitManager.FootToMm(glyph.Height));
        return new ChainFact(
            index,
            request.Source.IsPerimeter,
            along.X,
            along.Y,
            UnitManager.FootToMm(request.Line.Origin.DotProduct(normal)),
            witnesses,
            labels,
            request.Source.WallAxisGapMm,
            BackGapMm: 0,
            BeyondGapMm: 0,
            Room: string.Empty,
            RoomAreaM2: 0);
    }

    private static void NoteGiven(IReadOnlyList<DimensionPlacementRequest> requests, DimLine source, bool[] keep, LedgerOwner?[] assignedOwners)
    {
        var owners = new SortedSet<int>();
        for (int k = 0; k < keep.Length; k++)
        {
            if (!keep[k])
            {
                owners.Add(requests[assignedOwners[k]!.Value.Chain].Source.TraceId);
            }
        }

        if (owners.Count > 0 && source.TraceId != 0)
        {
            DimLineJournal.Note(DimLineJournal.Dimensions, "#" + source.TraceId + " ledger gave " + keep.Count(static kept => !kept) + " to " + string.Join(" ", owners.Select(static id => "#" + id)));
        }
    }

    // Грань не дошла до NewDimension. ledger — отдана другой цепочке и там встала.
    private static string MissText(PreparedDimensionReferences placement, bool[] keep)
    {
        var parts = new SortedDictionary<long, string>(placement.Miss);
        var keptHosts = new HashSet<long>();
        for (int index = 0; index < placement.Faces.Count; index++)
        {
            long hostId = placement.Faces[index].HostId;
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

    // Leave-one-out снял одну грань: какие именно дошли — по стабильной ссылке.
    private static bool[] Landed(Document doc, List<PlanLineDimensioner.PickedFace> faces, bool[] keep, Dimension dimension)
    {
        HashSet<string> references = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
        return [.. faces.Select((face, k) => keep[k] && references.Contains(face.Reference.ConvertToStableRepresentation(doc)))];
    }

    private static Line WithOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (XYZ start, XYZ end) = PlanarMath.ExtendEnds(startPoint, endPoint, overhangFt);
        XYZ overhangStart = new(start.X, start.Y, startPoint.Z);
        XYZ overhangEnd = new(end.X, end.Y, endPoint.Z);
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}

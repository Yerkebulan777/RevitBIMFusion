using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Свидетели: стены на GenLevel и прямые оси Grid, перпендикулярные линии. Колонны не свидетели.
// Стена ближе NearbyParallelFaceMm снимает ось. Грань — по UV-коробке на секущей.
internal static class PlanLineDimensioner
{
    private const double Epsilon = 1e-9;
    private const int NewDimensionAttempts = 3;
    private const int RejectZ = 1;
    private const int RejectClip = 2;
    private const int RejectCoplanar = 4;

    private static readonly ILogger _logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(PlanLineDimensioner));

    internal readonly record struct CachedFace(
        Reference Reference,
        XYZ Normal,
        XYZ Center,
        double ThicknessMm,
        double LengthMm,
        double ZMin,
        double ZMax,
        XYZ[] Corners,
        long HostId);

    // Грань, ушедшая в размер: углы — для фактов цепочки (Grid — концы оси), HostId — как у DimensionFacePick.
    internal readonly record struct PickedFace(Reference Reference, XYZ[] Corners, long HostId, WitnessHost Host);

    internal readonly record struct FaceCandidate(PickedFace Face, DimensionFacePick Pick, long RawId);

    // cutZ — секущая вида: грани стен, которые её не пересекают, в размер не идут.
    internal sealed class GeometryCache(double cutZ) : IDisposable
    {
        private readonly Options _options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _sideFaces = [];
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _solidFaces = [];
        private readonly Dictionary<ElementId, Reference?> _gridReferences = [];

        internal double CutZ { get; } = cutZ;

        // Ось вида читается один раз за прогон: счёт граней в склейке и выборе победителя спрашивает её на каждую пару.
        internal Reference? GridReference(Grid grid, View view)
        {
            if (!_gridReferences.TryGetValue(grid.Id, out Reference? reference))
            {
                reference = ReadGridReference(grid, view);
                _gridReferences[grid.Id] = reference;
            }

            return reference;
        }

        internal IReadOnlyList<CachedFace> SideFaces(Wall wall)
        {
            if (_sideFaces.TryGetValue(wall.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            foreach (Reference reference in CollectSideFaceReferences(wall))
            {
                if (wall.GetGeometryObjectFromReference(reference) is PlanarFace planar)
                {
                    faces.Add(FromPlanar(reference, planar, wall));
                }
            }

            _sideFaces[wall.Id] = faces;
            return faces;
        }

        internal IReadOnlyList<CachedFace> SolidFaces(Wall wall)
        {
            if (_solidFaces.TryGetValue(wall.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            GeometryElement? geometry = wall.get_Geometry(_options);
            if (geometry is not null)
            {
                CollectSolidFaces(geometry, wall, faces);
            }

            _solidFaces[wall.Id] = faces;
            return faces;
        }

        // Все стены снимка вида. Повторный вызов для той же стены читает словари.
        internal void LoadWalls(Document doc, PlanHostSnapshot hosts)
        {
            foreach (PlanHostSnapshot.Host host in hosts.Hosts)
            {
                if (host.IsWall && doc.GetElement(host.Id) is Wall wall)
                {
                    _ = SideFaces(wall);
                    _ = SolidFaces(wall);
                }
            }
        }

        public void Dispose()
        {
            _sideFaces.Clear();
            _solidFaces.Clear();
            _gridReferences.Clear();
            _options.Dispose();
        }
    }

    // Тот же набор идёт в NewDimension и в счёт DimLineScore.
    // miss — Id линии, у которого не осталось грани: gone, thin, level, skip, curtain, skew, grid, z, clip, coplanar, noface, near, ends.
    internal static List<PickedFace> CollectReferences(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        GeometryCache cache,
        Dictionary<long, string>? miss = null)
    {
        List<FaceCandidate> candidates = CollectCandidates(view, line, elementIds, cache, miss);
        IReadOnlyList<DimensionFacePick> picks = [.. candidates.Select(item => item.Pick)];
        string?[]? dropped = miss is null ? null : new string?[candidates.Count];
        IReadOnlyList<int> kept = DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm, dropped);
        return ResolveReferences(candidates, kept, dropped, miss);
    }

    // Без конкуренции близких граней: шаг 12 сначала снимает общие грани непересекающих линий.
    internal static List<FaceCandidate> CollectCandidates(
        View view, Line line, IReadOnlyList<long> elementIds, GeometryCache cache, Dictionary<long, string>? miss = null)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            return [];
        }

        var faces = new List<(PickedFace Face, DimensionFacePick Pick)>();
        var candidates = new List<FaceCandidate>();

        foreach (long rawId in elementIds)
        {
            if (rawId == 0)
            {
                continue;
            }

            int before = faces.Count;
            string? skip = Witness(view, line, cache, rawId, faces);
            if (faces.Count == before)
            {
                if (miss is not null && skip is not null)
                {
                    miss[rawId] = skip;
                }
            }
            else
            {
                for (int index = before; index < faces.Count; index++)
                {
                    candidates.Add(new FaceCandidate(faces[index].Face, faces[index].Pick, rawId));
                }
            }
        }

        return candidates;
    }

    internal static List<PickedFace> ResolveReferences(
        IReadOnlyList<FaceCandidate> candidates, IReadOnlyList<int> kept, string?[]? dropped, Dictionary<long, string>? miss)
    {
        if (miss is not null)
        {
            var keptHosts = new HashSet<long>();
            foreach (int index in kept)
            {
                _ = keptHosts.Add(candidates[index].RawId);
                _ = miss.Remove(candidates[index].RawId);
            }

            for (int index = 0; index < candidates.Count; index++)
            {
                long rawId = candidates[index].RawId;
                if (keptHosts.Contains(rawId))
                {
                    continue;
                }

                string? reason = dropped?[index];
                if (reason is null)
                {
                    continue;
                }
                if (!miss.TryGetValue(rawId, out string? previous) || (reason == "ends" && previous != "ends"))
                {
                    miss[rawId] = reason;
                }
            }
        }

        return [.. kept.Select(index => candidates[index].Face)];
    }

    private static string? Witness(
        View view,
        Line line,
        GeometryCache cache,
        long rawId,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        Element? element = view.Document.GetElement(ElementIdHelper.Create(rawId));
        if (element is null)
        {
            return "gone";
        }

        if (element is Wall wall)
        {
            if (BoundaryWeightResolver.IsThinWall(wall))
            {
                return "thin";
            }

            return IsOnPlanLevel(wall, view) ? AppendWitnesses(wall, line, cache, faces) : "level";
        }

        if (element is Grid grid)
        {
            return AppendGrid(grid, line, view, cache, faces) ? null : "grid";
        }

        return "skip";
    }

    // Меньше двух references — размера нет. traceId — только для предупреждения: чей запрос не создался.
    internal static Dimension? TryCreateDimension(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type,
        int traceId)
    {
        if (references.Count < 2)
        {
            return null;
        }

        if (TryNewDimensionAttempts(view, dimensionLine, references, type, NewDimensionAttempts, _logger) is Dimension accepted)
        {
            return accepted;
        }

        for (int drop = 0; drop < references.Count; drop++)
        {
            List<Reference> without = [.. references.Where((_, index) => index != drop)];
            if (TryNewDimensionAttempts(view, dimensionLine, without, type, attempts: 1, failureLogger: null) is Dimension kept)
            {
                return kept;
            }
        }

        _logger.LogWarning(
            "Цепочка #{Trace} не создана: {Attempts} попыток и исключение каждой привязки. Привязок: {Count} ({Hosts}).",
            traceId,
            NewDimensionAttempts,
            references.Count,
            FailureService.DescribeReferences(view.Document, references));
        return null;
    }

    private static Dimension? TryNewDimensionAttempts(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type,
        int attempts,
        ILogger? failureLogger)
    {
        if (references.Count < 2)
        {
            return null;
        }

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            ILogger? logger = attempt == attempts ? failureLogger : null;
            using SubTransaction sub = new(view.Document);
            if (sub.Start() != TransactionStatus.Started)
            {
                continue;
            }

            Dimension? created = DimensionHelper.CreateDimension(
                view,
                dimensionLine,
                references,
                type,
                offset: null,
                logger);
            if (created is null)
            {
                continue;
            }

            if (HasNonPositiveValue(created))
            {
                if (DimLineJournal.IsDebugEnabled(DimStep.Dimensions))
                {
                    failureLogger?.LogDebug("Попытка отклонена: нулевой или отрицательный размер. Привязок: {Count}.", references.Count);
                }

                return null;
            }

            if (sub.Commit() == TransactionStatus.Committed)
            {
                return created;
            }
        }

        return null;
    }

    private static bool HasNonPositiveValue(Dimension dimension)
    {
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (segment.Value is double length && length <= 0)
            {
                return true;
            }
        }

        if (anySegment)
        {
            return false;
        }

        try
        {
            return dimension.Value is double whole && whole <= 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    // null — грань добавлена. Иначе почему стена не дала ни одной.
    private static string? AppendWitnesses(
        Wall wall,
        Line line,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        if (BoundaryWeightResolver.IsCurtain(wall))
        {
            return "curtain";
        }

        // Непрямая стена — свидетель без классификации оси.
        WitnessHost host = WitnessHost.Other;
        if (wall.Location is LocationCurve { Curve: Line locationLine })
        {
            host = LineDimensionWitness.Classify(line.Direction, locationLine.Direction);
            if (host == WitnessHost.Other)
            {
                return "skew";
            }
        }

        int flags = 0;
        int before = faces.Count;
        AppendWallFaces(wall, host, line.Direction, line, cache, faces, ref flags);
        if (faces.Count > before)
        {
            return null;
        }

        if ((flags & RejectCoplanar) != 0)
        {
            return "coplanar";
        }

        if ((flags & RejectClip) != 0)
        {
            return "clip";
        }

        return (flags & RejectZ) != 0 ? "z" : "noface";
    }

    // Ось перпендикулярна размерной линии. Положение вдоль — как у грани, в тех же целых мм.
    // false — ось не перпендикулярна, без ссылки или вне полосы.
    private static bool AppendGrid(
        Grid grid,
        Line line,
        View view,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        if (grid.Curve is not Line axis
            || !axis.IsBound
            || line.Direction.IsZeroLength()
            || LineDimensionWitness.Classify(line.Direction, axis.Direction) != WitnessHost.Crossing
            || cache.GridReference(grid, view) is not Reference reference)
        {
            return false;
        }

        XYZ origin = line.GetEndPoint(0);
        XYZ direction = line.Direction.Normalize();
        XYZ[] ends = [axis.GetEndPoint(0), axis.GetEndPoint(1)];
        DimensionFaceClip.ClipSpan span = DimensionFaceClip.Of(origin, direction, ends);
        double clipLength = line.IsBound ? line.Length : span.AlongMax;
        if (!DimensionFaceClip.Hits(span, clipLength))
        {
            return false;
        }

        long gridId = ElementIdHelper.GetRaw(grid.Id);
        faces.Add((
            new PickedFace(reference, ends, gridId, WitnessHost.Grid),
            new DimensionFacePick(
                Thickness: 0,
                FaceLength: UnitManager.FootToWholeMm(axis.ApproximateLength),
                Along: UnitManager.FootToWholeMm(DimensionFaceClip.AlongForPick(span, clipLength)),
                HostId: gridId,
                IsGrid: true)));
        return true;
    }

    private static Reference? ReadGridReference(Grid grid, View view)
    {
        using Options options = new()
        {
            ComputeReferences = true,
            IncludeNonVisibleObjects = true,
            View = view,
        };

        GeometryElement? geometry;
        try
        {
            geometry = grid.get_Geometry(options);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Ось {GridId} пропущена: геометрия недоступна.", grid.Id);
            return null;
        }

        if (geometry is null)
        {
            return null;
        }

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is Line { Reference: { } lineReference })
            {
                return lineReference;
            }
        }

        return null;
    }

    private static void AppendWallFaces(
        Wall wall,
        WitnessHost host,
        XYZ targetNormal,
        Line clipTo,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces,
        ref int flags)
    {
        if (targetNormal.IsZeroLength())
        {
            return;
        }

        XYZ normal = targetNormal.Normalize();
        var planes = new List<(XYZ Origin, XYZ Normal)>();
        foreach (CachedFace face in cache.SideFaces(wall).Concat(cache.SolidFaces(wall)))
        {
            TryAddCachedFace(face, host, normal, clipTo, cache.CutZ, planes, faces, ref flags);
        }
    }

    private static void CollectSolidFaces(
        GeometryElement geometry,
        Wall wall,
        List<CachedFace> faces)
    {
        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Faces.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planar && planar.Reference is not null)
                {
                    faces.Add(FromPlanar(planar.Reference, planar, wall));
                }
            }
        }
    }

    private static CachedFace FromPlanar(Reference reference, PlanarFace planar, Wall wall)
    {
        // Стык/stacked: Width и HostId с элемента ссылки, иначе выемка слоя не схлопнется.
        Wall host = wall.Document.GetElement(reference.ElementId) is Wall fromRef ? fromRef : wall;
        if (host.Document.GetElement(host.StackedWallOwnerId) is Wall owner)
        {
            host = owner;
        }

        XYZ[] corners = FaceCorners(planar);
        return new CachedFace(
            reference,
            planar.FaceNormal,
            FaceCenter(planar),
            UnitManager.FootToWholeMm(host.Width),
            FaceLengthMm(planar),
            Math.Min(Math.Min(corners[0].Z, corners[1].Z), Math.Min(corners[2].Z, corners[3].Z)),
            Math.Max(Math.Max(corners[0].Z, corners[1].Z), Math.Max(corners[2].Z, corners[3].Z)),
            corners,
            ElementIdHelper.GetRaw(host.Id));
    }

    private static void TryAddCachedFace(
        CachedFace face,
        WitnessHost host,
        XYZ normal,
        Line clipTo,
        double cutZ,
        List<(XYZ Origin, XYZ Normal)> planes,
        List<(PickedFace Face, DimensionFacePick Pick)> faces,
        ref int flags)
    {
        if (!VectorHelper.IsParallel(face.Normal, normal))
        {
            return;
        }

        if (face.ZMax < cutZ - Epsilon || face.ZMin > cutZ + Epsilon)
        {
            flags |= RejectZ;
            return;
        }

        XYZ origin = clipTo.GetEndPoint(0);
        DimensionFaceClip.ClipSpan span = DimensionFaceClip.Of(origin, clipTo.Direction, face.Corners);
        double clipLength = clipTo.IsBound ? clipTo.Length : span.AlongMax;
        if (!DimensionFaceClip.Hits(span, clipLength))
        {
            flags |= RejectClip;
            return;
        }

        if (IsCoplanarAdded(planes, face.Center))
        {
            flags |= RejectCoplanar;
            return;
        }

        planes.Add((face.Center, face.Normal));
        faces.Add((
            new PickedFace(face.Reference, face.Corners, face.HostId, host),
            new DimensionFacePick(
                face.ThicknessMm,
                face.LengthMm,
                UnitManager.FootToWholeMm(DimensionFaceClip.AlongForPick(span, clipLength)),
                face.HostId)));
    }

    // Исключение на внутреннем слое оставляет уже собранный наружный.
    private static List<Reference> CollectSideFaceReferences(Wall wall)
    {
        var result = new List<Reference>();
        try
        {
            foreach (ShellLayerType layer in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            {
                result.AddRange(HostObjectUtils.GetSideFaces(wall, layer)?.OfType<Reference>() ?? []);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Стена {WallId}: грани прочитаны частично. Привязок: {Count}.", wall.Id, result.Count);
        }

        return result;
    }

    internal static XYZ[] FaceCorners(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        UV minUMaxV = new(box.Min.U, box.Max.V);
        UV maxUMinV = new(box.Max.U, box.Min.V);
        return
        [
            face.Evaluate(box.Min),
            face.Evaluate(box.Max),
            face.Evaluate(minUMaxV),
            face.Evaluate(maxUMinV),
        ];
    }

    private static XYZ FaceCenter(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        UV mid = new((box.Min.U + box.Max.U) * 0.5, (box.Min.V + box.Max.V) * 0.5);
        return face.Evaluate(mid);
    }

    // Только XY: Z — высота стены, иначе торец и фасад одинаково «длинные».
    private static double FaceLengthMm(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        XYZ u = face.XVector;
        XYZ v = face.YVector;
        double alongU = new XYZ(u.X, u.Y, 0).GetLength() * (box.Max.U - box.Min.U);
        double alongV = new XYZ(v.X, v.Y, 0).GetLength() * (box.Max.V - box.Min.V);
        return UnitManager.FootToWholeMm(Math.Max(alongU, alongV));
    }

    private static bool IsCoplanarAdded(List<(XYZ Origin, XYZ Normal)> planes, XYZ origin)
    {
        foreach ((XYZ addedOrigin, XYZ addedNormal) in planes)
        {
            XYZ offset = origin - addedOrigin;
            double distanceToPlane = Math.Abs(offset.DotProduct(addedNormal));
            if (distanceToPlane < Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    // Базовый этаж = GenLevel активного Floor Plan (как ElementLevelFilter).
    private static bool IsOnPlanLevel(Element element, View view) =>
        view.GenLevel is not null && element.LevelId == view.GenLevel.Id;
}

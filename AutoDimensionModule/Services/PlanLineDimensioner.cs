using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уникальным BoundaryElementId линии. Общего DTO линии нет.
// Свидетели: стены OST_Walls на GenLevel и прямые оси Grid, перпендикулярные линии.
// Колонны не свидетели. Стена ближе NearbyParallelFaceMm к оси снимает ось.
// Reference грани — секущая Cut Plane по Z; UV-коробка грани в пределах FaceOffsetReachFactor × PerimeterOffsetMm.
internal static class PlanLineDimensioner
{
    private const double Epsilon = 1e-9;
    private const int NewDimensionAttempts = 3;

    private static readonly ILogger _logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(PlanLineDimensioner));

    internal readonly record struct CachedFace(
        Reference Reference,
        XYZ Normal,
        XYZ Center,
        double ThicknessMm,
        double LengthMm,
        double ZMin,
        double ZMax,
        XYZ Corner00,
        XYZ Corner11,
        XYZ Corner01,
        XYZ Corner10,
        long HostId);

    internal sealed class GeometryCache : IDisposable
    {
        private readonly Options _options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _sideFaces = [];
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _solidFaces = [];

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

        public void Dispose() => _options.Dispose();
    }

    // Тот же набор идёт в NewDimension и в счёт DimLineScore.
    internal static List<Reference> CollectReferences(View view, Line line, IReadOnlyList<long> elementIds, GeometryCache cache)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            return [];
        }

        var faces = new List<(Reference Reference, DimensionFacePick Pick)>();

        foreach (long rawId in elementIds)
        {
            if (rawId == 0)
            {
                continue;
            }

            ElementId elementId = ElementIdHelper.Create(rawId);
            Element? element = view.Document.GetElement(elementId);
            if (element is null)
            {
                continue;
            }

            if (element is Wall wall && IsOnPlanLevel(wall, view))
            {
                AppendWitnesses(wall, line, cache, faces);
            }
            else if (element is Grid grid)
            {
                AppendGrid(grid, line, view, faces);
            }
        }

        IReadOnlyList<DimensionFacePick> picks = [.. faces.Select(item => item.Pick)];
        return [.. DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm).Select(index => faces[index].Reference)];
    }

    // Меньше двух references — размера нет.
    internal static Dimension? TryCreateDimension(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type)
    {
        if (references.Count < 2)
        {
            return null;
        }

        Dimension? created = TryNewDimensionAttempts(
            view,
            dimensionLine,
            references,
            type,
            NewDimensionAttempts,
            _logger);
        if (AcceptPositive(view, created) is Dimension accepted)
        {
            return accepted;
        }

        for (int drop = 0; drop < references.Count; drop++)
        {
            List<Reference> without = [.. references.Where((_, index) => index != drop)];

            created = TryNewDimensionAttempts(view, dimensionLine, without, type, attempts: 1, failureLogger: null);
            if (AcceptPositive(view, created) is Dimension kept)
            {
                return kept;
            }
        }

        _logger.LogWarning(
            "NewDimension could not create a chain after {Attempts} attempts on {Count} references ({Hosts}) and leave-one-out",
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
            Dimension? created = DimensionHelper.CreateDimension(
                view,
                dimensionLine,
                references,
                type,
                offset: null,
                logger);
            if (created is not null)
            {
                return created;
            }
        }

        return null;
    }

    private static Dimension? AcceptPositive(View view, Dimension? created)
    {
        if (created is null)
        {
            return null;
        }

        if (!HasNonPositiveValue(created))
        {
            return created;
        }

        _logger.LogWarning(
            "Deleted dimension {Id}: non-positive value ({Hosts})",
            created.Id,
            FailureService.DescribeDimensionHosts(created));
        _ = view.Document.Delete(created.Id);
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

    private static void AppendWitnesses(
        Wall wall,
        Line line,
        GeometryCache cache,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        if (BoundaryWeightResolver.IsCurtain(wall))
        {
            return;
        }

        // Непрямая стена — свидетель без классификации оси.
        if (wall.Location is not LocationCurve { Curve: Line locationLine }
            || LineDimensionWitness.Classify(line.Direction, locationLine.Direction)
                is LineDimensionWitnessKind.Along or LineDimensionWitnessKind.Crossing)
        {
            AppendWallFaces(wall, line.Direction, line, cache, faces);
        }
    }

    // Ось перпендикулярна размерной линии. Положение вдоль — как у грани, в тех же целых мм.
    private static void AppendGrid(
        Grid grid,
        Line line,
        View view,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        if (grid.Curve is not Line axis
            || !axis.IsBound
            || line.Direction.IsZeroLength()
            || LineDimensionWitness.Classify(line.Direction, axis.Direction) != LineDimensionWitnessKind.Crossing
            || !TryGridReference(grid, view, out Reference reference))
        {
            return;
        }

        XYZ origin = line.GetEndPoint(0);
        XYZ direction = line.Direction.Normalize();
        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        double perpMin = double.PositiveInfinity;
        double perpMax = double.NegativeInfinity;
        Accumulate(axis.GetEndPoint(0));
        Accumulate(axis.GetEndPoint(1));

        double clipLength = line.IsBound ? line.Length : alongMax;
        if (!DimensionFaceClip.Hits(
                alongMin,
                alongMax,
                perpMin,
                perpMax,
                clipLength,
                UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm)))
        {
            return;
        }

        faces.Add((
            reference,
            new DimensionFacePick(
                Thickness: 0,
                FaceLength: UnitManager.FootToWholeMm(axis.ApproximateLength),
                Along: UnitManager.FootToWholeMm(DimensionFaceClip.AlongForPick(alongMin, alongMax, clipLength)),
                HostId: ElementIdHelper.GetRaw(grid.Id),
                IsGrid: true)));

        void Accumulate(XYZ corner)
        {
            XYZ offset = corner - origin;
            double along = offset.DotProduct(direction);
            double perp = PlanarMath.CrossZ(offset, direction);
            alongMin = Math.Min(alongMin, along);
            alongMax = Math.Max(alongMax, along);
            perpMin = Math.Min(perpMin, perp);
            perpMax = Math.Max(perpMax, perp);
        }
    }

    private static bool TryGridReference(Grid grid, View view, out Reference reference)
    {
        reference = null!;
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
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return false;
        }

        if (geometry is null)
        {
            return false;
        }

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is Line { Reference: { } lineReference })
            {
                reference = lineReference;
                return true;
            }
        }

        return false;
    }

    private static void AppendWallFaces(
        Wall wall,
        XYZ targetNormal,
        Line clipTo,
        GeometryCache cache,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        if (targetNormal.IsZeroLength())
        {
            return;
        }

        XYZ normal = targetNormal.Normalize();
        var planes = new List<(XYZ Origin, XYZ Normal)>();
        foreach (CachedFace face in cache.SideFaces(wall).Concat(cache.SolidFaces(wall)))
        {
            TryAddCachedFace(face, normal, clipTo, planes, faces);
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

        BoundingBoxUV box = planar.GetBoundingBox();
        UV minUMaxV = new(box.Min.U, box.Max.V);
        UV maxUMinV = new(box.Max.U, box.Min.V);
        XYZ corner00 = planar.Evaluate(box.Min);
        XYZ corner11 = planar.Evaluate(box.Max);
        XYZ corner01 = planar.Evaluate(minUMaxV);
        XYZ corner10 = planar.Evaluate(maxUMinV);
        return new CachedFace(
            reference,
            planar.FaceNormal,
            FaceCenter(planar),
            UnitManager.FootToWholeMm(host.Width),
            FaceLengthMm(planar),
            Math.Min(Math.Min(corner00.Z, corner11.Z), Math.Min(corner01.Z, corner10.Z)),
            Math.Max(Math.Max(corner00.Z, corner11.Z), Math.Max(corner01.Z, corner10.Z)),
            corner00,
            corner11,
            corner01,
            corner10,
            ElementIdHelper.GetRaw(host.Id));
    }

    private static void TryAddCachedFace(
        CachedFace face,
        XYZ normal,
        Line clipTo,
        List<(XYZ Origin, XYZ Normal)> planes,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        double cutZ = PlanDimensionSettings.CutZ;
        if (!VectorHelper.IsParallel(face.Normal, normal)
            || face.ZMax < cutZ - Epsilon
            || face.ZMin > cutZ + Epsilon)
        {
            return;
        }

        XYZ origin = clipTo.GetEndPoint(0);
        XYZ direction = clipTo.Direction;
        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        double perpMin = double.PositiveInfinity;
        double perpMax = double.NegativeInfinity;
        Accumulate(face.Corner00);
        Accumulate(face.Corner11);
        Accumulate(face.Corner01);
        Accumulate(face.Corner10);

        double clipLength = clipTo.IsBound ? clipTo.Length : alongMax;
        if (!DimensionFaceClip.Hits(
                alongMin,
                alongMax,
                perpMin,
                perpMax,
                clipLength,
                UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm))
            || IsCoplanarAdded(planes, face.Center))
        {
            return;
        }

        planes.Add((face.Center, face.Normal));
        faces.Add((
            face.Reference,
            new DimensionFacePick(
                face.ThicknessMm,
                face.LengthMm,
                UnitManager.FootToWholeMm(DimensionFaceClip.AlongForPick(alongMin, alongMax, clipLength)),
                face.HostId)));

        void Accumulate(XYZ corner)
        {
            XYZ offset = corner - origin;
            double along = offset.DotProduct(direction);
            double perp = PlanarMath.CrossZ(offset, direction);
            alongMin = Math.Min(alongMin, along);
            alongMax = Math.Max(alongMax, along);
            perpMin = Math.Min(perpMin, perp);
            perpMax = Math.Max(perpMax, perp);
        }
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
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
        }

        return result;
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

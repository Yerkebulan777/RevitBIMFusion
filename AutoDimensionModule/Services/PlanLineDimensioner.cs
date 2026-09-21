using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
// До граней: только OST_Walls на GenLevel активного плана (колонны не свидетели).
// Reference грани — секущая Cut Plane по Z; UV-коробка грани в пределах 1,5 × PerimeterOffsetMm.
internal static class PlanLineDimensioner
{
    private const double Epsilon = 1e-9;
    private const int NewDimensionAttempts = 3;

    private static readonly ILogger _logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(PlanLineDimensioner));

    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);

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
        XYZ Corner10);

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

            double thicknessMm = UnitManager.FootToWholeMm(wall.Width);
            var faces = new List<CachedFace>();
            foreach (Reference reference in CollectSideFaceReferences(wall))
            {
                if (wall.GetGeometryObjectFromReference(reference) is PlanarFace planar)
                {
                    faces.Add(FromPlanar(reference, planar, thicknessMm));
                }
            }

            _sideFaces[wall.Id] = faces;
            return faces;
        }

        internal IReadOnlyList<CachedFace> SolidFaces(Element element, double thicknessMm)
        {
            if (_solidFaces.TryGetValue(element.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            GeometryElement? geometry = element.get_Geometry(_options);
            if (geometry is not null)
            {
                CollectSolidFaces(geometry, thicknessMm, faces);
            }

            _solidFaces[element.Id] = faces;
            return faces;
        }

        public void Dispose() => _options.Dispose();
    }

    internal static Dimension? TryCreate(View view, DimensionPlacementRequest request, GeometryCache cache)
    {
        IReadOnlyList<long> elementIds = request.Ids;
        if (elementIds is null || elementIds.Count == 0)
        {
            return null;
        }

        Line line = request.Line;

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

            if (element is Wall wall && IsWallCategory(wall))
            {
                if (!IsOnPlanLevel(wall, view))
                {
                    continue;
                }

                AppendWitnesses(wall, line, cache, faces);
            }
        }

        var references = new List<Reference>();
        IReadOnlyList<DimensionFacePick> picks = [.. faces.Select(item => item.Pick)];
        foreach (int index in DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm))
        {
            references.Add(faces[index].Reference);
        }

        return references.Count < 2
            ? null
            : TryCreateDimension(view, request.DimensionLine, references, request.Type);
    }

    private static Dimension? TryCreateDimension(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type)
    {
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

        _logger.LogWarning(
            "NewDimension failed after {Attempts} attempts with {Count} references ({Hosts}); trying leave-one-out",
            NewDimensionAttempts,
            references.Count,
            FailureService.DescribeReferences(view.Document, references));

        for (int drop = 0; drop < references.Count; drop++)
        {
            var without = new List<Reference>(references.Count - 1);
            for (int index = 0; index < references.Count; index++)
            {
                if (index != drop)
                {
                    without.Add(references[index]);
                }
            }

            created = TryNewDimensionAttempts(view, dimensionLine, without, type, attempts: 1, failureLogger: null);
            if (AcceptPositive(view, created) is Dimension kept)
            {
                _logger.LogWarning(
                    "NewDimension rejected {Dropped} of {FullCount} face references; created with {KeptCount} ({Hosts})",
                    1,
                    references.Count,
                    without.Count,
                    FailureService.DescribeReferences(view.Document, without));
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
                if (attempt > 1)
                {
                    _logger.LogWarning(
                        "NewDimension succeeded on attempt {Attempt} of {Attempts} with {Count} references",
                        attempt,
                        attempts,
                        references.Count);
                }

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
        XYZ lineDirection = line.Direction;
        if (BoundaryWeightResolver.IsCurtain(wall))
        {
            return;
        }

        if (wall.Location is not LocationCurve { Curve: Line locationLine })
        {
            AppendWallFaces(wall, lineDirection, line, cache, faces);
            return;
        }

        LineDimensionWitnessKind kind = LineDimensionWitness.Classify(
            lineDirection,
            locationLine.Direction);
        if (kind is LineDimensionWitnessKind.Along or LineDimensionWitnessKind.Crossing)
        {
            AppendWallFaces(wall, lineDirection, line, cache, faces);
        }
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
        long hostId = ElementIdHelper.GetRaw(wall.Id);
        foreach (CachedFace face in cache.SideFaces(wall))
        {
            TryAddCachedFace(face, hostId, normal, clipTo, planes, faces);
        }

        if (planes.Count > 0)
        {
            return;
        }

        foreach (CachedFace face in cache.SolidFaces(wall, UnitManager.FootToWholeMm(wall.Width)))
        {
            TryAddCachedFace(face, hostId, normal, clipTo, planes, faces);
        }
    }

    private static void CollectSolidFaces(
        GeometryElement geometry,
        double thicknessMm,
        List<CachedFace> faces)
    {
        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is GeometryInstance instance)
            {
                GeometryElement? instanceGeometry = instance.GetInstanceGeometry();
                if (instanceGeometry is not null)
                {
                    CollectSolidFaces(instanceGeometry, thicknessMm, faces);
                }

                continue;
            }

            if (geometryObject is not Solid solid || solid.Faces.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planar && planar.Reference is not null)
                {
                    faces.Add(FromPlanar(planar.Reference, planar, thicknessMm));
                }
            }
        }
    }

    private static CachedFace FromPlanar(Reference reference, PlanarFace planar, double thicknessMm)
    {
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
            thicknessMm,
            FaceLengthMm(planar),
            Math.Min(Math.Min(corner00.Z, corner11.Z), Math.Min(corner01.Z, corner10.Z)),
            Math.Max(Math.Max(corner00.Z, corner11.Z), Math.Max(corner01.Z, corner10.Z)),
            corner00,
            corner11,
            corner01,
            corner10);
    }

    private static void TryAddCachedFace(
        CachedFace face,
        long hostId,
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
                hostId)));

        void Accumulate(XYZ corner)
        {
            XYZ offset = corner - origin;
            double along = offset.DotProduct(direction);
            double perp = PlanarMath.CrossZ(offset, direction);
            if (along < alongMin)
            {
                alongMin = along;
            }

            if (along > alongMax)
            {
                alongMax = along;
            }

            if (perp < perpMin)
            {
                perpMin = perp;
            }

            if (perp > perpMax)
            {
                perpMax = perp;
            }
        }
    }

    private static List<Reference> CollectSideFaceReferences(Wall wall)
    {
        var result = new List<Reference>();
        try
        {
            AddLayer(ShellLayerType.Exterior);
            AddLayer(ShellLayerType.Interior);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return result;
        }

        return result;

        void AddLayer(ShellLayerType layer)
        {
            IList<Reference> layerFaces = HostObjectUtils.GetSideFaces(wall, layer);
            if (layerFaces is null)
            {
                return;
            }

            result.AddRange(layerFaces.OfType<Reference>());
        }
    }

    private static XYZ FaceCenter(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        UV mid = new((box.Min.U + box.Max.U) * 0.5, (box.Min.V + box.Max.V) * 0.5);
        return face.Evaluate(mid);
    }

    private static double FaceLengthMm(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        double alongU = face.XVector.GetLength() * (box.Max.U - box.Min.U);
        double alongV = face.YVector.GetLength() * (box.Max.V - box.Min.V);
        double maxAlong = Math.Max(alongU, alongV);
        return UnitManager.FootToWholeMm(maxAlong);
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

    private static bool IsWallCategory(Element element) =>
        element.Category is not null && element.Category.Id == _wallCategoryId;

    // Базовый этаж = GenLevel активного Floor Plan (как ElementLevelFilter).
    private static bool IsOnPlanLevel(Element element, View view) =>
        view.GenLevel is not null && element.LevelId == view.GenLevel.Id;
}

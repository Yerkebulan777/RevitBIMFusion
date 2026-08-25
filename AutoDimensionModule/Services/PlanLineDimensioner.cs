using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
// До граней: только OST_Walls на GenLevel активного плана.
// Reference грани — только если её Z пересекает view range (Top … View Depth).
internal static class PlanLineDimensioner
{
    // Прежний автосозданный тип: размеры с него снимаем при повторном запуске, сам тип не создаём.
    internal const string LegacyDimensionTypeName = "RevitBIMFusion DIM";

    private const double Epsilon = 1e-9;

    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);

    private static readonly double _lineOverhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);

    internal static void RemovePrevious(Document doc, View view, IReadOnlyList<DimensionType> types, ILogger? logger)
    {
        HashSet<ElementId> typeIds = [.. types.Select(type => type.Id)];
        DimensionType? legacy = DimensionHelper.GetLinearDimensionTypes(doc)
            .FirstOrDefault(type => type.Name == LegacyDimensionTypeName);
        if (legacy is not null)
        {
            _ = typeIds.Add(legacy.Id);
        }

        if (typeIds.Count == 0)
        {
            return;
        }

        List<ElementId> ids =
        [
            .. new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Dimension))
                .WhereElementIsNotElementType()
                .Where(element => typeIds.Contains(element.GetTypeId()))
                .Select(element => element.Id),
        ];
        if (ids.Count == 0)
        {
            return;
        }

        _ = doc.Delete(ids);
        logger?.LogDebug("dimensions: removed previous {Count}", ids.Count);
    }

    internal static Dimension? TryCreate(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        DimensionType dimensionType,
        ILogger? logger)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            LogSkip(logger, "no-ids", refs: 0, faces: 0, edges: 0, elementIds, miss: []);
            return null;
        }

        Line dimensionLine = WithOverhang(line);
        PlanZRange visibleZ = view is ViewPlan plan ? PlanZRange.From(plan) : PlanZRange.Empty;

        var faces = new List<(Reference Reference, DimensionFacePick Pick)>();
        List<long> miss = [];
        List<long> categorySkip = [];
        List<long> levelSkip = [];
        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };

        foreach (long rawId in elementIds)
        {
            if (rawId == 0)
            {
                continue;
            }

            Element? element = view.Document.GetElement(TopologyXyz.CreateElementId(rawId));
            if (element is null)
            {
                miss.Add(rawId);
                continue;
            }

            if (element is not Wall wall || !IsWallCategory(wall))
            {
                categorySkip.Add(rawId);
                continue;
            }

            if (!IsOnPlanLevel(wall, view))
            {
                levelSkip.Add(rawId);
                continue;
            }

            int before = faces.Count;
            AppendWitnesses(wall, line, options, visibleZ, faces);
            if (faces.Count == before)
            {
                miss.Add(rawId);
            }
        }

        if (categorySkip.Count > 0)
        {
            logger?.LogDebug("dimensions category-skip: {Ids}", FormatIds(categorySkip));
        }

        if (levelSkip.Count > 0)
        {
            logger?.LogDebug("dimensions level-skip: {Ids}", FormatIds(levelSkip));
        }

        var references = new List<Reference>();
        IReadOnlyList<DimensionFacePick> picks = [.. faces.Select(item => item.Pick)];
        foreach (int index in DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm))
        {
            references.Add(faces[index].Reference);
        }

        if (references.Count < 2)
        {
            LogSkip(logger, "refs", references.Count, faces.Count, edges: 0, elementIds, miss);
            return null;
        }

        Dimension? dimension = DimensionHelper.CreateDimension(view, dimensionLine, references, dimensionType, offset: null, logger);
        if (dimension is not null)
        {
            return dimension;
        }

        LogSkip(logger, "create", references.Count, faces.Count, edges: 0, elementIds, miss);
        return null;
    }

    private static void AppendWitnesses(
        Wall wall,
        Line line,
        Options options,
        PlanZRange visibleZ,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        XYZ lineDirection = line.Direction;
        if (BoundaryWeightResolver.IsCurtain(wall))
        {
            return;
        }

        if (wall.Location is not LocationCurve { Curve: Line locationLine })
        {
            AppendWallFaces(wall, lineDirection, line, options, visibleZ, faces);
            return;
        }

        LineDimensionWitnessKind kind = LineDimensionWitness.Classify(
            TopologyXyz.ToTopologyPoint(lineDirection),
            TopologyXyz.ToTopologyPoint(locationLine.Direction));
        if (kind == LineDimensionWitnessKind.Along || kind == LineDimensionWitnessKind.Crossing)
        {
            AppendWallFaces(wall, lineDirection, line, options, visibleZ, faces);
        }
    }

    private static void AppendWallFaces(
        Wall wall,
        XYZ targetNormal,
        Line clipTo,
        Options options,
        PlanZRange visibleZ,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        if (targetNormal.IsZeroLength())
        {
            return;
        }

        XYZ normal = targetNormal.Normalize();
        var planes = new List<(XYZ Origin, XYZ Normal)>();
        foreach (Reference reference in CollectSideFaceReferences(wall))
        {
            TryAddWallFace(
                wall,
                reference,
                wall.GetGeometryObjectFromReference(reference) as PlanarFace,
                normal,
                clipTo,
                visibleZ,
                planes,
                faces);
        }

        if (planes.Count > 0)
        {
            return;
        }

        GeometryElement? geometry = wall.get_Geometry(options);
        if (geometry is null)
        {
            return;
        }

        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Faces.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planar)
                {
                    TryAddWallFace(wall, planar.Reference, planar, normal, clipTo, visibleZ, planes, faces);
                }
            }
        }
    }

    private static void TryAddWallFace(
        Wall wall,
        Reference? reference,
        PlanarFace? planar,
        XYZ normal,
        Line clipTo,
        PlanZRange visibleZ,
        List<(XYZ Origin, XYZ Normal)> planes,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        if (reference is null || planar is null || !VectorHelper.IsParallel(planar.FaceNormal, normal))
        {
            return;
        }

        if (!visibleZ.Overlaps(planar))
        {
            return;
        }

        XYZ point = FaceCenter(planar);
        if (!IsOnClipLine(clipTo, point) || IsCoplanarAdded(planes, point))
        {
            return;
        }

        planes.Add((point, planar.FaceNormal));
        faces.Add((
            reference,
            new DimensionFacePick(
                TopologyXyz.GetRawElementId(wall.Id),
                UnitManager.FootToWholeMm(wall.Width),
                FaceLengthMm(planar),
                AlongMm(clipTo, point))));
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

    private static double AlongMm(Line clipTo, XYZ point) =>
        UnitManager.FootToWholeMm((point - clipTo.GetEndPoint(0)).DotProduct(clipTo.Direction));

    private static double FaceLengthMm(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        double alongU = face.XVector.GetLength() * (box.Max.U - box.Min.U);
        double alongV = face.YVector.GetLength() * (box.Max.V - box.Min.V);
        return UnitManager.FootToWholeMm(Math.Max(alongU, alongV));
    }

    private static bool IsOnClipLine(Line clipTo, XYZ point)
    {
        if (!clipTo.IsBound)
        {
            return true;
        }

        double along = (point - clipTo.GetEndPoint(0)).DotProduct(clipTo.Direction);
        return along >= -Epsilon && along <= clipTo.Length + Epsilon;
    }

    private static bool IsCoplanarAdded(List<(XYZ Origin, XYZ Normal)> planes, XYZ origin)
    {
        foreach ((XYZ addedOrigin, XYZ addedNormal) in planes)
        {
            if (Math.Abs((origin - addedOrigin).DotProduct(addedNormal)) < Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    private static void LogSkip(
        ILogger? logger,
        string reason,
        int refs,
        int faces,
        int edges,
        IReadOnlyList<long>? elementIds,
        IReadOnlyList<long> miss)
    {
        logger?.LogDebug(
            "dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}",
            reason,
            refs,
            faces,
            edges,
            FormatIds(elementIds),
            FormatIds(miss));
    }

    private static string FormatIds(IReadOnlyList<long>? ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return "-";
        }

        string text = string.Join(", ", ids.Where(static id => id != 0));
        return text.Length == 0 ? "-" : text;
    }

    private static bool IsWallCategory(Element element) =>
        element.Category is not null && element.Category.Id == _wallCategoryId;

    // Базовый этаж стены = GenLevel активного Floor Plan (как ElementLevelFilter).
    private static bool IsOnPlanLevel(Wall wall, View view) =>
        view.GenLevel is not null && wall.LevelId == view.GenLevel.Id;

    // Z view range: TopClipPlane … ViewDepthPlane. Empty — нет пересечения ни с одной гранью.
    private readonly record struct PlanZRange(double Min, double Max)
    {
        public static PlanZRange Empty { get; } = new(double.PositiveInfinity, double.NegativeInfinity);

        public static PlanZRange From(ViewPlan plan)
        {
            PlanViewRange range = plan.GetViewRange();
            double top = PlaneZ(plan, range, PlanViewPlane.TopClipPlane, unboundedHigh: true);
            double depth = PlaneZ(plan, range, PlanViewPlane.ViewDepthPlane, unboundedHigh: false);
            return depth <= top ? new PlanZRange(depth, top) : new PlanZRange(top, depth);
        }

        public bool Overlaps(PlanarFace face)
        {
            BoundingBoxUV box = face.GetBoundingBox();
            double z00 = face.Evaluate(box.Min).Z;
            double z11 = face.Evaluate(box.Max).Z;
            double z01 = face.Evaluate(new UV(box.Min.U, box.Max.V)).Z;
            double z10 = face.Evaluate(new UV(box.Max.U, box.Min.V)).Z;
            double faceMin = Math.Min(Math.Min(z00, z11), Math.Min(z01, z10));
            double faceMax = Math.Max(Math.Max(z00, z11), Math.Max(z01, z10));
            return faceMax >= Min - Epsilon && faceMin <= Max + Epsilon;
        }

        private static double PlaneZ(ViewPlan plan, PlanViewRange range, PlanViewPlane plane, bool unboundedHigh)
        {
            ElementId levelId = range.GetLevelId(plane);
            double offset = range.GetOffset(plane);
            if (levelId == ElementId.InvalidElementId || offset == PlanViewRange.Unlimited)
            {
                return unboundedHigh ? double.PositiveInfinity : double.NegativeInfinity;
            }

            if (plan.Document.GetElement(levelId) is Level level)
            {
                return level.ProjectElevation + offset;
            }

            return (plan.GenLevel?.ProjectElevation ?? plan.Origin.Z) + offset;
        }
    }

    private static Line WithOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (TopologyPoint start, TopologyPoint end) = DimensionLineOverhang.Extend(TopologyXyz.ToTopologyPoint(startPoint), TopologyXyz.ToTopologyPoint(endPoint), _lineOverhangFt);
        return Line.CreateBound(TopologyXyz.ToXyz(start, startPoint.Z), TopologyXyz.ToXyz(end, endPoint.Z));
    }
}

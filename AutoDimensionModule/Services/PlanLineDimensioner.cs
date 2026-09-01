using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
// До граней: OST_Walls и OST_StructuralColumns на GenLevel активного плана.
// Reference грани — только если её Z пересекает view range (Top … View Depth).
internal static class PlanLineDimensioner
{
    private const double Epsilon = 1e-9;

    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);
    private static readonly ElementId _columnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    private static readonly double _lineOverhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);

    internal static Dimension? TryCreate(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        DimensionType dimensionType)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            return null;
        }

        Line dimensionLine = WithOverhang(line);
        PlanZRange visibleZ = view is ViewPlan plan ? PlanZRange.From(plan) : PlanZRange.Empty;

        var faces = new List<(Reference Reference, DimensionFacePick Pick)>();
        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };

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

                AppendWitnesses(wall, line, options, visibleZ, faces);
                continue;
            }

            if (element is FamilyInstance column && IsColumnCategory(column))
            {
                if (!IsOnPlanLevel(column, view))
                {
                    continue;
                }

                AppendColumnFaces(column, line, options, visibleZ, faces);
            }
        }

        var references = new List<Reference>();
        IReadOnlyList<DimensionFacePick> picks = [.. faces.Select(item => item.Pick)];
        foreach (int index in DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm))
        {
            references.Add(faces[index].Reference);
        }

        if (references.Count < 2)
        {
            return null;
        }

        return DimensionHelper.CreateDimension(view, dimensionLine, references, dimensionType);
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
            lineDirection,
            locationLine.Direction);
        if (kind is LineDimensionWitnessKind.Along or LineDimensionWitnessKind.Crossing)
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
            TryAddFace(
                UnitManager.FootToWholeMm(wall.Width),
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

        AppendSolidFaces(
            geometry,
            UnitManager.FootToWholeMm(wall.Width),
            normal,
            clipTo,
            visibleZ,
            planes,
            faces);
    }

    private static void AppendColumnFaces(
        FamilyInstance column,
        Line line,
        Options options,
        PlanZRange visibleZ,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        XYZ lineDirection = line.Direction;
        if (lineDirection.IsZeroLength())
        {
            return;
        }

        GeometryElement? geometry = column.get_Geometry(options);
        if (geometry is null)
        {
            return;
        }

        BoundingBoxXYZ? box = column.get_BoundingBox(null);
        double thicknessMm = 0;
        if (box is not null)
        {
            double minExtent = Math.Min(box.Max.X - box.Min.X, box.Max.Y - box.Min.Y);
            thicknessMm = UnitManager.FootToWholeMm(minExtent);
        }

        AppendSolidFaces(
            geometry,
            thicknessMm,
            lineDirection.Normalize(),
            line,
            visibleZ,
            [],
            faces);
    }

    private static void AppendSolidFaces(
        GeometryElement geometry,
        double thicknessMm,
        XYZ normal,
        Line clipTo,
        PlanZRange visibleZ,
        List<(XYZ Origin, XYZ Normal)> planes,
        List<(Reference Reference, DimensionFacePick Pick)> faces)
    {
        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is GeometryInstance instance)
            {
                GeometryElement? instanceGeometry = instance.GetInstanceGeometry();
                if (instanceGeometry is not null)
                {
                    AppendSolidFaces(instanceGeometry, thicknessMm, normal, clipTo, visibleZ, planes, faces);
                }

                continue;
            }

            if (geometryObject is not Solid solid || solid.Faces.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planar)
                {
                    TryAddFace(thicknessMm, planar.Reference, planar, normal, clipTo, visibleZ, planes, faces);
                }
            }
        }
    }

    private static void TryAddFace(
        double thicknessMm,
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
                thicknessMm,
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

    private static double AlongMm(Line clipTo, XYZ point)
    {
            XYZ origin = clipTo.GetEndPoint(0);
            XYZ offset = point - origin;
            double alongFt = offset.DotProduct(clipTo.Direction);
        return UnitManager.FootToWholeMm(alongFt);
    }

    private static double FaceLengthMm(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        double alongU = face.XVector.GetLength() * (box.Max.U - box.Min.U);
        double alongV = face.YVector.GetLength() * (box.Max.V - box.Min.V);
        double maxAlong = Math.Max(alongU, alongV);
        return UnitManager.FootToWholeMm(maxAlong);
    }

    private static bool IsOnClipLine(Line clipTo, XYZ point)
    {
        if (!clipTo.IsBound)
        {
            return true;
        }

        XYZ offset = point - clipTo.GetEndPoint(0);
        double along = offset.DotProduct(clipTo.Direction);
        double maxAlong = clipTo.Length + Epsilon;
        return along >= -Epsilon && along <= maxAlong;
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

    private static bool IsColumnCategory(Element element) =>
        element.Category is not null && element.Category.Id == _columnCategoryId;

    // Базовый этаж = GenLevel активного Floor Plan (как ElementLevelFilter).
    private static bool IsOnPlanLevel(Element element, View view) =>
        view.GenLevel is not null && element.LevelId == view.GenLevel.Id;

    // Z view range: TopClipPlane … ViewDepthPlane. Empty — нет пересечения ни с одной гранью.
    private readonly record struct PlanZRange(double Min, double Max)
    {
        public static PlanZRange Empty { get; } = new(double.PositiveInfinity, double.NegativeInfinity);

        public static PlanZRange From(ViewPlan plan)
        {
            PlanViewRange range = plan.GetViewRange();
            double top = PlaneZ(plan, range, PlanViewPlane.TopClipPlane, unboundedHigh: true);
            double depth = PlaneZ(plan, range, PlanViewPlane.ViewDepthPlane, unboundedHigh: false);
            PlanZRange ordered = depth <= top ? new PlanZRange(depth, top) : new PlanZRange(top, depth);
            return ordered;
        }

        public bool Overlaps(PlanarFace face)
        {
            BoundingBoxUV box = face.GetBoundingBox();
            UV minUMaxV = new(box.Min.U, box.Max.V);
            UV maxUMinV = new(box.Max.U, box.Min.V);
            double z00 = face.Evaluate(box.Min).Z;
            double z11 = face.Evaluate(box.Max).Z;
            double z01 = face.Evaluate(minUMaxV).Z;
            double z10 = face.Evaluate(maxUMinV).Z;
            double faceMin = Math.Min(Math.Min(z00, z11), Math.Min(z01, z10));
            double faceMax = Math.Max(Math.Max(z00, z11), Math.Max(z01, z10));
            double overlapMin = Min - Epsilon;
            double overlapMax = Max + Epsilon;
            return faceMax >= overlapMin && faceMin <= overlapMax;
        }

        private static double PlaneZ(ViewPlan plan, PlanViewRange range, PlanViewPlane plane, bool unboundedHigh)
        {
            ElementId levelId = range.GetLevelId(plane);
            double offset = range.GetOffset(plane);

            if (levelId == ElementId.InvalidElementId || levelId == PlanViewRange.Unlimited)
            {
                double unbounded = unboundedHigh ? double.PositiveInfinity : double.NegativeInfinity;
                return unbounded;
            }
            else if (plan.Document.GetElement(levelId) is Level level)
            {
                double elevation = level.ProjectElevation + offset;
                return elevation;
            }

            double fallbackElevation = plan.GenLevel?.ProjectElevation ?? plan.Origin.Z;
            return fallbackElevation + offset;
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
        (XYZ start, XYZ end) = DimensionLineOverhang.Extend(startPoint, endPoint, _lineOverhangFt);
        XYZ overhangStart = new(start.X, start.Y, startPoint.Z);
        XYZ overhangEnd = new(end.X, end.Y, endPoint.Z);
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}

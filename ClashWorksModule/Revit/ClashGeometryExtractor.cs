using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal readonly record struct OverlayTriangle(XYZ A, XYZ B, XYZ C, XYZ Normal);

internal readonly record struct OverlaySegment(XYZ Start, XYZ End, bool IsIntersection);

internal sealed record ClashOverlayGeometry(IReadOnlyList<OverlayTriangle> Triangles, IReadOnlyList<OverlaySegment> Segments, Box3D Bounds);

internal sealed class ExtractedElementGeometry : IDisposable
{
    private readonly List<IDisposable> _disposables = [];

    public List<Solid> Solids { get; } = [];
    public List<(Mesh Mesh, Transform? Transform)> Meshes { get; } = [];

    public void Track(IDisposable disposable) => _disposables.Add(disposable);

    public void Dispose()
    {
        foreach (Solid solid in Solids)
        {
            solid.Dispose();
        }
        Solids.Clear();

        foreach (IDisposable item in _disposables)
        {
            item.Dispose();
        }
        _disposables.Clear();
        Meshes.Clear();
    }
}

internal static class ClashGeometryExtractor
{
    private const double SurfaceOffsetFeet = 0.005;
    private const double EdgeOffsetFeet = SurfaceOffsetFeet + 0.002;
    private const double IntersectionOffsetFeet = SurfaceOffsetFeet + 0.004;
    private const double DegenerateNormalThreshold = 1e-9;
    private const double BoxIntersectionTolerance = 1e-4;
    private const double MinSectionBoxDimensionFeet = 0.01;
    private const double BoundsSafetyPaddingFeet = 0.05;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashGeometryExtractor));

    public static Box3D? TryGetHostBox(Element element, Transform? transform = null)
    {
        using BoundingBoxXYZ? box = element.get_BoundingBox(null);
        return box is null ? null : TransformBoundingBox(box, transform);
    }

    public static ExtractedElementGeometry ExtractElementSolidsAndMeshes(Element element, Transform? transform = null)
    {
        var result = new ExtractedElementGeometry();
        try
        {
            CollectGeometry(element, transform, result);
            if (element is FamilyInstance familyInstance && familyInstance.GetSubComponentIds() is { Count: > 0 } subIds)
            {
                Document doc = element.Document;
                foreach (ElementId subId in subIds)
                {
                    if (subId.ToElement<Element>(doc) is { } subElement)
                    {
                        CollectGeometry(subElement, transform, result);
                    }
                }
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public static (List<Solid> Solids, Box3D? CombinedBox) TryComputeSolidIntersections(IReadOnlyList<Solid> firstSolids, IReadOnlyList<Solid> secondSolids)
    {
        var intersections = new List<Solid>();
        Box3D? combinedBox = null;

        if (firstSolids.Count == 0 || secondSolids.Count == 0)
        {
            return (intersections, combinedBox);
        }

        var firstBoxes = new Box3D?[firstSolids.Count];
        for (int i = 0; i < firstSolids.Count; i++)
        {
            firstBoxes[i] = TryGetSolidHostBox(firstSolids[i]);
        }

        var secondBoxes = new Box3D?[secondSolids.Count];
        for (int j = 0; j < secondSolids.Count; j++)
        {
            secondBoxes[j] = TryGetSolidHostBox(secondSolids[j]);
        }

        for (int i = 0; i < firstSolids.Count; i++)
        {
            Box3D? boxA = firstBoxes[i];
            if (boxA is null)
            {
                continue;
            }

            for (int j = 0; j < secondSolids.Count; j++)
            {
                Box3D? boxB = secondBoxes[j];
                if (boxB is null || !boxA.Value.Intersects(boxB.Value, BoxIntersectionTolerance))
                {
                    continue;
                }

                try
                {
                    Solid intersect = BooleanOperationsUtils.ExecuteBooleanOperation(
                        firstSolids[i], secondSolids[j], BooleanOperationsType.Intersect);
                    if (intersect.Faces.Size > 0)
                    {
                        intersections.Add(intersect);
                        if (TryGetSolidHostBox(intersect) is { } intersectBox)
                        {
                            combinedBox = combinedBox is { } current ? current.Union(intersectBox) : intersectBox;
                        }
                    }
                    else
                    {
                        intersect.Dispose();
                    }
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                {
                    _logger.LogDebug(ex, "Solid boolean intersection failed for solid pair ({FirstIndex}, {SecondIndex})", i, j);
                }
            }
        }

        return (intersections, combinedBox);
    }

    public static ClashOverlayGeometry? BuildOverlayGeometry(IReadOnlyList<Solid> linkedSolids, IReadOnlyList<(Mesh Mesh, Transform? Transform)> linkedMeshes, Box3D? fallbackLinkedBox, IReadOnlyList<Solid> intersectionSolids, Box3D sectionBox)
    {
        var triangles = new List<OverlayTriangle>();
        var segments = new List<OverlaySegment>();

        using Solid? sectionBoxSolid = CreateSectionBoxSolid(sectionBox);
        foreach (Solid solid in linkedSolids)
        {
            AppendSolidGeometry(solid, sectionBoxSolid, sectionBox, triangles, segments);
        }

        foreach ((Mesh mesh, Transform? meshTransform) in linkedMeshes)
        {
            AppendMeshGeometry(mesh, meshTransform, sectionBox, triangles, segments);
        }

        if (linkedSolids.Count == 0 && linkedMeshes.Count == 0
            && fallbackLinkedBox is { } fallback && fallback.TryIntersect(sectionBox) is { } clamped)
        {
            AppendBoxWireframe(clamped, segments);
        }

        foreach (Solid intersectionSolid in intersectionSolids)
        {
            AppendSolidEdges(intersectionSolid, sectionBox, isIntersection: true, filterByBox: true, segments);
        }

        if (triangles.Count == 0 && segments.Count == 0)
        {
            return null;
        }

        Box3D bounds = ComputeOverlayBounds(triangles, segments).Expand(BoundsSafetyPaddingFeet);
        return new ClashOverlayGeometry(triangles, segments, bounds);
    }

    private static Box3D? TransformBoundingBox(BoundingBoxXYZ box, Transform? parentTransform)
    {
        using Transform boxTransform = box.Transform;
        using Transform? combined = parentTransform is not null ? parentTransform.Multiply(boxTransform) : null;
        Transform full = combined ?? boxTransform;
        XYZ min = box.Min;
        XYZ max = box.Max;

        if (!IsFinite(min) || !IsFinite(max))
        {
            return null;
        }

        Span<(double X, double Y, double Z)> corners = stackalloc (double, double, double)[8];
        int index = 0;
        for (int ix = 0; ix < 2; ix++)
        {
            double x = ix == 0 ? min.X : max.X;
            for (int iy = 0; iy < 2; iy++)
            {
                double y = iy == 0 ? min.Y : max.Y;
                for (int iz = 0; iz < 2; iz++)
                {
                    double z = iz == 0 ? min.Z : max.Z;
                    XYZ pt = full.OfPoint(new XYZ(x, y, z));
                    corners[index++] = (pt.X, pt.Y, pt.Z);
                }
            }
        }

        return Box3D.FromPoints(corners);
    }

    private static Box3D? TryGetSolidHostBox(Solid solid)
    {
        if (solid.Faces.Size == 0)
        {
            return null;
        }

        using BoundingBoxXYZ? box = solid.GetBoundingBox();
        return box is null ? null : TransformBoundingBox(box, null);
    }

    private static void CollectGeometry(Element element, Transform? transform, ExtractedElementGeometry target)
    {
        if (TryCollectAtDetailLevel(element, transform, ViewDetailLevel.Fine, target))
        {
            return;
        }
        if (TryCollectAtDetailLevel(element, transform, ViewDetailLevel.Medium, target))
        {
            return;
        }

        _ = TryCollectAtDetailLevel(element, transform, ViewDetailLevel.Coarse, target);
    }

    private static bool TryCollectAtDetailLevel(Element element, Transform? transform, ViewDetailLevel detailLevel, ExtractedElementGeometry target)
    {
        using var options = new Options
        {
            DetailLevel = detailLevel,
            IncludeNonVisibleObjects = false,
            ComputeReferences = false,
        };

        GeometryElement? root = element.get_Geometry(options);
        if (root is null)
        {
            return false;
        }

        int beforeSolids = target.Solids.Count;
        int beforeMeshes = target.Meshes.Count;
        target.Track(root);
        WalkGeometryElement(root, transform, target);
        return target.Solids.Count > beforeSolids || target.Meshes.Count > beforeMeshes;
    }

    private static void WalkGeometryElement(GeometryElement geometryElement, Transform? currentTransform, ExtractedElementGeometry target)
    {
        foreach (GeometryObject obj in geometryElement)
        {
            switch (obj)
            {
                case Solid solid when solid.Faces.Size > 0:
                    AddSolid(solid, currentTransform, target);
                    break;
                case Mesh mesh when mesh.NumTriangles > 0:
                    target.Meshes.Add((mesh, currentTransform));
                    break;
                case GeometryInstance instance:
                    // GetInstanceGeometry applies the family instance transform (including reflection/mirroring) natively.
                    GeometryElement? instanceGeometry = instance.GetInstanceGeometry();
                    if (instanceGeometry is not null)
                    {
                        target.Track(instanceGeometry);
                        WalkGeometryElement(instanceGeometry, currentTransform, target);
                    }
                    break;
            }
        }
    }

    private static void AddSolid(Solid solid, Transform? currentTransform, ExtractedElementGeometry target)
    {
        if (currentTransform is null || currentTransform.IsIdentity)
        {
            target.Solids.Add(SolidUtils.Clone(solid));
            return;
        }

        if (currentTransform.IsConformal && !currentTransform.HasReflection)
        {
            try
            {
                target.Solids.Add(SolidUtils.CreateTransformed(solid, currentTransform));
                return;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                _logger.LogDebug(ex, "SolidUtils.CreateTransformed rejected transform; falling back to face triangulation");
            }
        }

        AddSolidFacesAsMeshes(solid, currentTransform, target);
    }

    private static void AddSolidFacesAsMeshes(Solid solid, Transform currentTransform, ExtractedElementGeometry target)
    {
        foreach (Face face in solid.Faces)
        {
            Mesh? mesh = face.Triangulate(0.5);
            if (mesh is not null && mesh.NumTriangles > 0)
            {
                target.Track(mesh);
                target.Meshes.Add((mesh, currentTransform));
            }
            else
            {
                mesh?.Dispose();
            }
        }
    }

    private static Solid? CreateSectionBoxSolid(Box3D sectionBox)
    {
        if (sectionBox.MaxX - sectionBox.MinX <= MinSectionBoxDimensionFeet
            || sectionBox.MaxY - sectionBox.MinY <= MinSectionBoxDimensionFeet
            || sectionBox.MaxZ - sectionBox.MinZ <= MinSectionBoxDimensionFeet)
        {
            return null;
        }

        var min = new XYZ(sectionBox.MinX, sectionBox.MinY, sectionBox.MinZ);
        var max = new XYZ(sectionBox.MaxX, sectionBox.MaxY, sectionBox.MaxZ);
        return SolidHelper.CreateSolidBoxByPoint(min, max);
    }

    private static void AppendSolidGeometry(Solid solid, Solid? sectionBoxSolid, Box3D sectionBox, List<OverlayTriangle> triangles, List<OverlaySegment> segments)
    {
        if (TryGetSolidHostBox(solid) is { } solidBox && !solidBox.Intersects(sectionBox, BoxIntersectionTolerance))
        {
            return;
        }

        Solid? clipped = null;
        bool clippedByBoolean = false;
        if (sectionBoxSolid is not null)
        {
            try
            {
                clipped = BooleanOperationsUtils.ExecuteBooleanOperation(solid, sectionBoxSolid, BooleanOperationsType.Intersect);
                clippedByBoolean = true;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                _logger.LogDebug(ex, "Section box boolean clip failed for linked solid; using box filter fallback");
                clipped?.Dispose();
                clipped = null;
            }
        }

        try
        {
            Solid activeSolid = clipped ?? solid;
            if (activeSolid.Faces.Size == 0)
            {
                return;
            }

            bool filterByBox = !clippedByBoolean;
            foreach (Face face in activeSolid.Faces)
            {
                using Mesh? mesh = face.Triangulate(0.5);
                if (mesh is null)
                {
                    continue;
                }

                int count = mesh.NumTriangles;
                for (int i = 0; i < count; i++)
                {
                    MeshTriangle tri = mesh.get_Triangle(i);
                    XYZ p0 = tri.get_Vertex(0);
                    XYZ p1 = tri.get_Vertex(1);
                    XYZ p2 = tri.get_Vertex(2);
                    if (filterByBox && !TriangleIntersectsBox(p0, p1, p2, sectionBox))
                    {
                        continue;
                    }

                    if (TryComputeTriangleNormal(p0, p1, p2, out XYZ normal))
                    {
                        XYZ offset = normal.Multiply(SurfaceOffsetFeet);
                        triangles.Add(new OverlayTriangle(p0 + offset, p1 + offset, p2 + offset, normal));
                    }
                }
            }

            AppendSolidEdges(activeSolid, sectionBox, isIntersection: false, filterByBox, segments);
        }
        finally
        {
            clipped?.Dispose();
        }
    }

    private static void AppendSolidEdges(Solid solid, Box3D sectionBox, bool isIntersection, bool filterByBox, List<OverlaySegment> segments)
    {
        double offsetFeet = isIntersection ? IntersectionOffsetFeet : EdgeOffsetFeet;

        foreach (Edge edge in solid.Edges)
        {
            IList<XYZ> points = edge.Tessellate();
            if (points.Count < 2)
            {
                continue;
            }

            Face? face0 = edge.GetFace(0);
            Face? face1 = edge.GetFace(1);
            int lastIndex = points.Count - 1;
            XYZ prevOffset = EvaluateEdgeOffset(edge, face0, face1, 0.0, offsetFeet);
            for (int i = 0; i < lastIndex; i++)
            {
                XYZ nextOffset = EvaluateEdgeOffset(edge, face0, face1, (double)(i + 1) / lastIndex, offsetFeet);
                XYZ rawStart = points[i];
                XYZ rawEnd = points[i + 1];
                if (!filterByBox || SegmentIntersectsBox(rawStart, rawEnd, sectionBox))
                {
                    segments.Add(new OverlaySegment(rawStart + prevOffset, rawEnd + nextOffset, isIntersection));
                }

                prevOffset = nextOffset;
            }
        }
    }

    private static XYZ EvaluateEdgeOffset(Edge edge, Face? face0, Face? face1, double parameter, double offsetFeet)
    {
        XYZ sum = XYZ.Zero;
        AddFaceNormal(edge, face0, parameter, ref sum);
        AddFaceNormal(edge, face1, parameter, ref sum);

        double length = sum.GetLength();
        return length < DegenerateNormalThreshold ? XYZ.Zero : sum.Divide(length).Multiply(offsetFeet);
    }

    private static void AddFaceNormal(Edge edge, Face? face, double parameter, ref XYZ sum)
    {
        if (face is null)
        {
            return;
        }

        try
        {
            UV uv = edge.EvaluateOnFace(parameter, face);
            XYZ normal = face.ComputeNormal(uv);
            if (IsFinite(normal))
            {
                sum += normal;
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Degenerate edge parameterization falls back to the remaining face or zero offset.
        }
    }

    private static void AppendMeshGeometry(Mesh mesh, Transform? transform, Box3D sectionBox, List<OverlayTriangle> triangles, List<OverlaySegment> segments)
    {
        bool reflected = transform?.HasReflection == true;
        int count = mesh.NumTriangles;
        for (int i = 0; i < count; i++)
        {
            MeshTriangle tri = mesh.get_Triangle(i);
            XYZ p0 = transform is null ? tri.get_Vertex(0) : transform.OfPoint(tri.get_Vertex(0));
            XYZ p1 = transform is null ? tri.get_Vertex(1) : transform.OfPoint(tri.get_Vertex(1));
            XYZ p2 = transform is null ? tri.get_Vertex(2) : transform.OfPoint(tri.get_Vertex(2));
            if (reflected)
            {
                (p1, p2) = (p2, p1);
            }

            if (!TriangleIntersectsBox(p0, p1, p2, sectionBox))
            {
                continue;
            }

            if (TryComputeTriangleNormal(p0, p1, p2, out XYZ normal))
            {
                XYZ faceOffset = normal.Multiply(SurfaceOffsetFeet);
                triangles.Add(new OverlayTriangle(p0 + faceOffset, p1 + faceOffset, p2 + faceOffset, normal));

                XYZ edgeOffset = normal.Multiply(EdgeOffsetFeet);
                XYZ e0 = p0 + edgeOffset;
                XYZ e1 = p1 + edgeOffset;
                XYZ e2 = p2 + edgeOffset;
                segments.Add(new OverlaySegment(e0, e1, IsIntersection: false));
                segments.Add(new OverlaySegment(e1, e2, IsIntersection: false));
                segments.Add(new OverlaySegment(e2, e0, IsIntersection: false));
            }
        }
    }

    private static bool TryComputeTriangleNormal(XYZ p0, XYZ p1, XYZ p2, out XYZ normal)
    {
        XYZ cross = (p1 - p0).CrossProduct(p2 - p0);
        double length = cross.GetLength();
        if (length < DegenerateNormalThreshold)
        {
            normal = XYZ.Zero;
            return false;
        }

        normal = cross.Divide(length);
        return true;
    }

    private static void AppendBoxWireframe(Box3D box, List<OverlaySegment> segments)
    {
        var p000 = new XYZ(box.MinX, box.MinY, box.MinZ);
        var p100 = new XYZ(box.MaxX, box.MinY, box.MinZ);
        var p010 = new XYZ(box.MinX, box.MaxY, box.MinZ);
        var p110 = new XYZ(box.MaxX, box.MaxY, box.MinZ);
        var p001 = new XYZ(box.MinX, box.MinY, box.MaxZ);
        var p101 = new XYZ(box.MaxX, box.MinY, box.MaxZ);
        var p011 = new XYZ(box.MinX, box.MaxY, box.MaxZ);
        var p111 = new XYZ(box.MaxX, box.MaxY, box.MaxZ);

        segments.Add(new OverlaySegment(p000, p100, IsIntersection: false));
        segments.Add(new OverlaySegment(p100, p110, IsIntersection: false));
        segments.Add(new OverlaySegment(p110, p010, IsIntersection: false));
        segments.Add(new OverlaySegment(p010, p000, IsIntersection: false));
        segments.Add(new OverlaySegment(p001, p101, IsIntersection: false));
        segments.Add(new OverlaySegment(p101, p111, IsIntersection: false));
        segments.Add(new OverlaySegment(p111, p011, IsIntersection: false));
        segments.Add(new OverlaySegment(p011, p001, IsIntersection: false));
        segments.Add(new OverlaySegment(p000, p001, IsIntersection: false));
        segments.Add(new OverlaySegment(p100, p101, IsIntersection: false));
        segments.Add(new OverlaySegment(p110, p111, IsIntersection: false));
        segments.Add(new OverlaySegment(p010, p011, IsIntersection: false));
    }

    private static bool TriangleIntersectsBox(XYZ p0, XYZ p1, XYZ p2, Box3D box)
    {
        double minX = Math.Min(p0.X, Math.Min(p1.X, p2.X));
        double maxX = Math.Max(p0.X, Math.Max(p1.X, p2.X));
        double minY = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y));
        double maxY = Math.Max(p0.Y, Math.Max(p1.Y, p2.Y));
        double minZ = Math.Min(p0.Z, Math.Min(p1.Z, p2.Z));
        double maxZ = Math.Max(p0.Z, Math.Max(p1.Z, p2.Z));
        return box.Intersects(new Box3D(minX, minY, minZ, maxX, maxY, maxZ), BoxIntersectionTolerance);
    }

    private static bool SegmentIntersectsBox(XYZ start, XYZ end, Box3D box)
    {
        double minX = Math.Min(start.X, end.X);
        double maxX = Math.Max(start.X, end.X);
        double minY = Math.Min(start.Y, end.Y);
        double maxY = Math.Max(start.Y, end.Y);
        double minZ = Math.Min(start.Z, end.Z);
        double maxZ = Math.Max(start.Z, end.Z);
        return box.Intersects(new Box3D(minX, minY, minZ, maxX, maxY, maxZ), BoxIntersectionTolerance);
    }

    private static Box3D ComputeOverlayBounds(IReadOnlyList<OverlayTriangle> triangles, IReadOnlyList<OverlaySegment> segments)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        double maxZ = double.NegativeInfinity;

        foreach (OverlayTriangle triangle in triangles)
        {
            Expand(triangle.A);
            Expand(triangle.B);
            Expand(triangle.C);
        }

        foreach (OverlaySegment segment in segments)
        {
            Expand(segment.Start);
            Expand(segment.End);
        }

        return new Box3D(minX, minY, minZ, maxX, maxY, maxZ);

        void Expand(XYZ point)
        {
            if (point.X < minX)
            {
                minX = point.X;
            }
            if (point.Y < minY)
            {
                minY = point.Y;
            }
            if (point.Z < minZ)
            {
                minZ = point.Z;
            }
            if (point.X > maxX)
            {
                maxX = point.X;
            }
            if (point.Y > maxY)
            {
                maxY = point.Y;
            }
            if (point.Z > maxZ)
            {
                maxZ = point.Z;
            }
        }
    }

    private static bool IsFinite(XYZ point) =>
        !double.IsNaN(point.X) && !double.IsInfinity(point.X)
        && !double.IsNaN(point.Y) && !double.IsInfinity(point.Y)
        && !double.IsNaN(point.Z) && !double.IsInfinity(point.Z);
}

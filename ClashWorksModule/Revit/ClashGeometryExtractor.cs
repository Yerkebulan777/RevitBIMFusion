using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal enum OverlaySegmentKind
{
    Link,
    Intersection,
    OpeningPreview,
}

internal readonly record struct OverlayTriangle(XYZ A, XYZ B, XYZ C, XYZ Normal);

internal readonly record struct OverlaySegment(XYZ Start, XYZ End, OverlaySegmentKind Kind);

internal sealed record ClashOverlayGeometry(IReadOnlyList<OverlayTriangle> Triangles, IReadOnlyList<OverlaySegment> Segments, Box3D Bounds)
{
    // Intersection edges alone do not stand in for the linked element.
    public bool DrawsLink => Triangles.Count > 0 || Segments.Any(segment => segment.Kind == OverlaySegmentKind.Link);
}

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
        return ClashGeometryBounds.FromBoundingBox(box, transform);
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
                    if (subId.ToElementOrDefault(doc) is { } subElement)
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

    // Bounds are optional for pruning, but a missing intersection box cannot prove a zone clear.
    internal static Box3D? TrySolidBounds(Solid solid)
    {
        try
        {
            return ClashGeometryBounds.FromSolid(solid);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Cannot measure solid bounds");
            return null;
        }
    }

    // The caller owns the pieces. An incomplete comparison must never authorize a status change.
    internal sealed record IntersectionResult(List<Solid> Solids, Exception? Error) : IDisposable
    {
        public void Dispose() => Solids.ForEach(piece => piece.Dispose());
        public bool? Intersects => Error is null ? Solids.Count != 0 : null;
    }

    public static IntersectionResult TryComputeSolidIntersections(IReadOnlyList<Solid> firstSolids, IReadOnlyList<Solid> secondSolids, Box3D?[]? firstBoxes = null)
    {
        if (firstSolids.Count == 0 || secondSolids.Count == 0)
        {
            return new IntersectionResult([], new ClashOpeningException("У элементов нет объёма."));
        }
        var pieces = new List<Solid>();
        double volume = 0;
        try
        {
            firstBoxes ??= firstSolids.Select(TrySolidBounds).ToArray();
            var secondBoxes = secondSolids.Select(TrySolidBounds).ToArray();
            for (int i = 0; i < firstSolids.Count; i++)
            {
                for (int j = 0; j < secondSolids.Count; j++)
                {
                    // Missing bounds only disable the shortcut.
                    if (firstBoxes[i] is { } a && secondBoxes[j] is { } b && !a.Intersects(b))
                    {
                        continue;
                    }

                    Solid piece = BooleanOperationsUtils.ExecuteBooleanOperation(
                        firstSolids[i], secondSolids[j], BooleanOperationsType.Intersect);
                    pieces.Add(piece);
                    double size = Math.Abs(piece.Volume);
                    if (size == 0)
                    {
                        pieces.RemoveAt(pieces.Count - 1);
                        piece.Dispose();
                        continue;
                    }
                    volume += size;
                }
            }
            if (double.IsNaN(volume) || double.IsInfinity(volume))
            {
                pieces.ForEach(piece => piece.Dispose());
                return new IntersectionResult([], new ClashOpeningException("Не удалось измерить объём пересечения."));
            }
            if (volume <= ClashOpeningGeometry.MinimumIntersectionVolume)
            {
                pieces.ForEach(piece => piece.Dispose());
                return new IntersectionResult([], null);
            }
            return new IntersectionResult(pieces, null);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            pieces.ForEach(piece => piece.Dispose());
            _logger.LogWarning(ex, "Solid intersection failed");
            return new IntersectionResult([], ex);
        }
        catch
        {
            pieces.ForEach(piece => piece.Dispose());
            throw;
        }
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
            segments.AddRange(BuildBoxSegments(clamped, OverlaySegmentKind.Link));
        }

        foreach (Solid intersectionSolid in intersectionSolids)
        {
            AppendSolidEdges(intersectionSolid, sectionBox, OverlaySegmentKind.Intersection, filterByBox: true, segments);
        }

        if (triangles.Count == 0 && segments.Count == 0)
        {
            return null;
        }

        Box3D bounds = ComputeOverlayBounds(triangles, segments).Expand(BoundsSafetyPaddingFeet);
        return new ClashOverlayGeometry(triangles, segments, bounds);
    }

    /// <summary>The overlay once the clash is gone from the model: without the outline of the common volume.</summary>
    public static ClashOverlayGeometry? WithoutIntersection(ClashOverlayGeometry? overlay)
    {
        if (overlay is null)
        {
            return null;
        }

        OverlaySegment[] segments = overlay.Segments.Where(segment => segment.Kind != OverlaySegmentKind.Intersection).ToArray();
        if (segments.Length == 0 && overlay.Triangles.Count == 0)
        {
            return null;
        }
        return overlay with { Segments = segments };
    }

    public static ClashOverlayGeometry? WithPreviewSegments(ClashOverlayGeometry? baseOverlay, IReadOnlyList<OverlaySegment>? previewSegments)
    {
        if (previewSegments is null || previewSegments.Count == 0)
        {
            return baseOverlay;
        }

        IReadOnlyList<OverlayTriangle> triangles = baseOverlay?.Triangles ?? [];
        var segments = new List<OverlaySegment>((baseOverlay?.Segments.Count ?? 0) + previewSegments.Count);
        if (baseOverlay is not null)
        {
            segments.AddRange(baseOverlay.Segments);
        }
        segments.AddRange(previewSegments);

        Box3D bounds = ComputeOverlayBounds(triangles, segments).Expand(BoundsSafetyPaddingFeet);
        return new ClashOverlayGeometry(triangles, segments, bounds);
    }

    // The frame moves the corners from the box's own axes; without one they are already world coordinates.
    public static OverlaySegment[] BuildBoxSegments(Box3D box, OverlaySegmentKind kind, Transform? frame = null)
    {
        XYZ Point(double x, double y, double z)
        {
            XYZ point = new(x, y, z);
            return frame?.OfPoint(point) ?? point;
        }

        // The corners of the near and the far Z face, counted round from (MinX, MinY).
        XYZ[] near =
        [
            Point(box.MinX, box.MinY, box.MinZ), Point(box.MaxX, box.MinY, box.MinZ), Point(box.MaxX, box.MaxY, box.MinZ), Point(box.MinX, box.MaxY, box.MinZ),
        ];
        XYZ[] far =
        [
            Point(box.MinX, box.MinY, box.MaxZ), Point(box.MaxX, box.MinY, box.MaxZ), Point(box.MaxX, box.MaxY, box.MaxZ), Point(box.MinX, box.MaxY, box.MaxZ),
        ];

        var segments = new OverlaySegment[12];
        for (int corner = 0; corner < 4; corner++)
        {
            int next = (corner + 1) % 4;
            segments[corner] = new OverlaySegment(near[corner], near[next], kind);
            segments[corner + 4] = new OverlaySegment(far[corner], far[next], kind);
            segments[corner + 8] = new OverlaySegment(near[corner], far[corner], kind);
        }

        return segments;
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
        if (TrySolidBounds(solid) is { } solidBox && !solidBox.Intersects(sectionBox, BoxIntersectionTolerance))
        {
            return;
        }

        Solid? clipped = null;
        if (sectionBoxSolid is not null)
        {
            try
            {
                clipped = BooleanOperationsUtils.ExecuteBooleanOperation(solid, sectionBoxSolid, BooleanOperationsType.Intersect);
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

            // A solid clipped to the section box lies inside it by construction; a solid Revit could not clip is filtered triangle by triangle.
            bool filterByBox = clipped is null;
            foreach (Face face in activeSolid.Faces)
            {
                using Mesh? mesh = face.Triangulate(0.5);
                if (mesh is null)
                {
                    continue;
                }

                int count = mesh.NumTriangles;
                ReserveCapacity(triangles, count);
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

            AppendSolidEdges(activeSolid, sectionBox, OverlaySegmentKind.Link, filterByBox, segments);
        }
        finally
        {
            clipped?.Dispose();
        }
    }

    private static void AppendSolidEdges(Solid solid, Box3D sectionBox, OverlaySegmentKind kind, bool filterByBox, List<OverlaySegment> segments)
    {
        double offsetFeet = kind == OverlaySegmentKind.Intersection ? IntersectionOffsetFeet : EdgeOffsetFeet;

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
                    segments.Add(new OverlaySegment(rawStart + prevOffset, rawEnd + nextOffset, kind));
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
            if (ClashGeometryBounds.IsFinite(normal))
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
        ReserveCapacity(triangles, count);
        ReserveCapacity(segments, count * 3);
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
                segments.Add(new OverlaySegment(e0, e1, OverlaySegmentKind.Link));
                segments.Add(new OverlaySegment(e1, e2, OverlaySegmentKind.Link));
                segments.Add(new OverlaySegment(e2, e0, OverlaySegmentKind.Link));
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

    private static void ReserveCapacity<T>(List<T> list, int additional)
    {
        int needed = list.Count + additional;
        if (list.Capacity < needed)
        {
            list.Capacity = needed;
        }
    }

    // A segment or a triangle reaches into the box when the box around its points does.
    private static bool SegmentIntersectsBox(XYZ start, XYZ end, Box3D box)
    {
        var bounds = new Box3D(
            Math.Min(start.X, end.X),
            Math.Min(start.Y, end.Y),
            Math.Min(start.Z, end.Z),
            Math.Max(start.X, end.X),
            Math.Max(start.Y, end.Y),
            Math.Max(start.Z, end.Z));
        return box.Intersects(bounds, BoxIntersectionTolerance);
    }

    private static bool TriangleIntersectsBox(XYZ a, XYZ b, XYZ c, Box3D box)
    {
        var bounds = new Box3D(
            Math.Min(a.X, Math.Min(b.X, c.X)),
            Math.Min(a.Y, Math.Min(b.Y, c.Y)),
            Math.Min(a.Z, Math.Min(b.Z, c.Z)),
            Math.Max(a.X, Math.Max(b.X, c.X)),
            Math.Max(a.Y, Math.Max(b.Y, c.Y)),
            Math.Max(a.Z, Math.Max(b.Z, c.Z)));
        return box.Intersects(bounds, BoxIntersectionTolerance);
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
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            minZ = Math.Min(minZ, point.Z);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
            maxZ = Math.Max(maxZ, point.Z);
        }
    }
}

using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningElement(Element Element, RevitLinkInstance? Link = null, Transform? ToProject = null)
{
    public string Key => Link is null ? Element.UniqueId : $"{Link.UniqueId}/{Element.UniqueId}";
}

internal sealed record PreExtractedClashSolids(
    Element FirstElement,
    IReadOnlyList<Solid> FirstSolids,
    bool FirstHasMeshes,
    Element SecondElement,
    IReadOnlyList<Solid> SecondSolids,
    bool SecondHasMeshes,
    bool HasSolidIntersection)
{
    public bool TryGet(Element element, out IReadOnlyList<Solid> solids, out bool hasMeshes)
    {
        if (ReferenceEquals(element, FirstElement))
        {
            solids = FirstSolids;
            hasMeshes = FirstHasMeshes;
            return true;
        }
        if (ReferenceEquals(element, SecondElement))
        {
            solids = SecondSolids;
            hasMeshes = SecondHasMeshes;
            return true;
        }
        solids = [];
        hasMeshes = false;
        return false;
    }
}

internal sealed record SourceMeasurementContext(
    ClashOpeningServiceKind ServiceKind,
    Transform Frame,
    (double Min, double Max) Depth,
    IReadOnlyList<Solid> HostSolids,
    IReadOnlyList<Solid>? PreExtractedSourceSolids = null,
    bool PreExtractedSourceHasMeshes = false,
    bool? PreComputedIntersection = null);

internal sealed class ClashOpeningException : InvalidOperationException
{
    public ClashOpeningException()
    {
    }

    public ClashOpeningException(string message) : base(message)
    {
    }

    public ClashOpeningException(string message, Exception innerException) : base(message, innerException)
    {
    }

    /// <summary>
    /// What the log adds to the message: the measurements and state that explain the rejection. Never shown to the user.
    /// </summary>
    public string? Details { get; init; }
}

internal static class ClashOpeningGeometry
{
    public const double MinimumIntersectionVolume = 1e-9;
    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningGeometry));

    public static bool TryGetServiceKind(Element element, out ClashOpeningServiceKind kind)
    {
        if (element.Category?.Id is not { } categoryId)
        {
            kind = default;
            return false;
        }

        switch (ElementIdHelper.GetRaw(categoryId))
        {
            case (long)BuiltInCategory.OST_PipeCurves:
            case (long)BuiltInCategory.OST_PipeFitting:
            case (long)BuiltInCategory.OST_PipeAccessory:
                kind = ClashOpeningServiceKind.Pipe;
                return true;
            case (long)BuiltInCategory.OST_DuctCurves:
            case (long)BuiltInCategory.OST_DuctFitting:
            case (long)BuiltInCategory.OST_DuctAccessory:
                kind = ClashOpeningServiceKind.Duct;
                return true;
            case (long)BuiltInCategory.OST_CableTray:
            case (long)BuiltInCategory.OST_CableTrayFitting:
            case (long)BuiltInCategory.OST_Conduit:
            case (long)BuiltInCategory.OST_ConduitFitting:
                kind = ClashOpeningServiceKind.Tray;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static Transform CreateFrame(ClashOpeningElement host, ClashOpeningElement source)
    {
        XYZ normal = XYZ.BasisZ;
        XYZ width = XYZ.BasisX;
        if (host.Element is Wall wall)
        {
            if (wall.Location is not LocationCurve { Curve: Line })
            {
                throw new ClashOpeningException("Для задания нужна прямая вертикальная стена.");
            }

            XYZ exterior = host.ToProject?.OfVector(wall.Orientation) ?? wall.Orientation;
            exterior = exterior.Normalize();
            if (Math.Abs(exterior.Z) > Tolerance)
            {
                throw new ClashOpeningException("Для задания нужна вертикальная стена.");
            }
            normal = new XYZ(exterior.X, exterior.Y, 0).Normalize();
            width = XYZ.BasisZ.CrossProduct(normal);
        }
        else if (source.Element is FamilyInstance family)
        {
            XYZ hand = source.ToProject?.OfVector(family.HandOrientation) ?? family.HandOrientation;
            var horizontal = new XYZ(hand.X, hand.Y, 0);
            if (horizontal.GetLength() > Tolerance)
            {
                width = horizontal.Normalize();
            }
        }
        else if (source.Element is MEPCurve { Location: LocationCurve { Curve: Line curve } })
        {
            XYZ direction = source.ToProject?.OfVector(curve.Direction) ?? curve.Direction;
            var horizontal = new XYZ(direction.X, direction.Y, 0);
            if (horizontal.GetLength() > Tolerance)
            {
                width = horizontal.Normalize();
            }
        }

        Transform frame = Transform.Identity;
        frame.BasisX = width;
        frame.BasisY = normal.CrossProduct(width);
        frame.BasisZ = normal;
        return frame;
    }

    public static (double Min, double Max) MeasureHostDepth(ClashOpeningElement host, Transform frame)
    {
        var hostObject = (HostObject)host.Element;
        IList<Reference> firstSide;
        IList<Reference> secondSide;
        if (hostObject is Wall)
        {
            firstSide = HostObjectUtils.GetSideFaces(hostObject, ShellLayerType.Exterior);
            secondSide = HostObjectUtils.GetSideFaces(hostObject, ShellLayerType.Interior);
        }
        else
        {
            firstSide = HostObjectUtils.GetTopFaces(hostObject);
            secondSide = HostObjectUtils.GetBottomFaces(hostObject);
        }

        double first = ReadFaceDepth(hostObject, firstSide, host.ToProject, frame.BasisZ);
        double second = ReadFaceDepth(hostObject, secondSide, host.ToProject, frame.BasisZ);
        if (Math.Abs(first - second) <= Tolerance)
        {
            throw new ClashOpeningException("Не удалось определить толщину конструкции.");
        }
        return (Math.Min(first, second), Math.Max(first, second));
    }

    public static ExtractedElementGeometry ExtractHostSolids(ClashOpeningElement host)
    {
        ExtractedElementGeometry hostGeometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(host.Element, host.ToProject);
        try
        {
            RequireSolids(hostGeometry);
            return hostGeometry;
        }
        catch
        {
            hostGeometry.Dispose();
            throw;
        }
    }

    public static void RequireValidSolids(IReadOnlyList<Solid> solids, bool hasMeshes)
    {
        if (solids.Count == 0 || hasMeshes || solids.Any(solid => !(Math.Abs(solid.Volume) > 0)))
        {
            throw new ClashOpeningException("Для расчёта задания нужны замкнутые объёмные тела обоих элементов.");
        }
    }

    public static Box3D MeasureSource(ClashOpeningElement source, SourceMeasurementContext context)
    {
        if (context.HostSolids.Count == 0)
        {
            throw new ClashOpeningException("Для расчёта задания нужны замкнутые объёмные тела обоих элементов.");
        }

        ExtractedElementGeometry? extractedSource = null;
        var insulationGeometries = new List<ExtractedElementGeometry>();
        try
        {
            IReadOnlyList<Solid> baseSourceSolids;
            if (context.PreExtractedSourceSolids is { } cached)
            {
                RequireValidSolids(cached, context.PreExtractedSourceHasMeshes);
                baseSourceSolids = cached;
            }
            else
            {
                extractedSource = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(source.Element, source.ToProject);
                RequireSolids(extractedSource);
                baseSourceSolids = extractedSource.Solids;
            }

            var insulationSolids = new List<Solid>();
            if (context.ServiceKind is ClashOpeningServiceKind.Pipe or ClashOpeningServiceKind.Duct)
            {
                CollectInsulationSolids(source, insulationSolids, insulationGeometries);
            }

            var sourceSolids = new List<Solid>(baseSourceSolids.Count + insulationSolids.Count);
            sourceSolids.AddRange(baseSourceSolids);
            sourceSolids.AddRange(insulationSolids);

            bool hasIntersection = context.PreComputedIntersection == true;
            if (!hasIntersection)
            {
                IReadOnlyList<Solid> solidsToCheck = context.PreComputedIntersection == false
                    ? insulationSolids
                    : sourceSolids;
                hasIntersection = solidsToCheck.Count > 0 && HasSolidIntersection(solidsToCheck, context.HostSolids);
            }
            if (!hasIntersection)
            {
                throw new ClashOpeningException("В текущей модели не найдено объёмное пересечение инженерного элемента и конструкции.");
            }

            using Transform toOpening = context.Frame.Inverse;
            using Plane lower = Plane.CreateByNormalAndOrigin(context.Frame.BasisZ, context.Frame.BasisZ * context.Depth.Min);
            using Plane upper = Plane.CreateByNormalAndOrigin(-context.Frame.BasisZ, context.Frame.BasisZ * context.Depth.Max);
            // Use the full body for fittings. For a run, keep its full section between the host faces.
            Box3D? bounds = source.Element is MEPCurve
                ? MeasureClippedSolids(sourceSolids, lower, upper, toOpening)
                : ClashGeometryBounds.MeasureSolids(sourceSolids, toOpening, MinimumIntersectionVolume);

            return bounds is { } result && result.MaxX - result.MinX > Tolerance && result.MaxY - result.MinY > Tolerance
                ? result
                : throw new ClashOpeningException("Не удалось измерить объёмный габарит инженерного элемента.");
        }
        finally
        {
            extractedSource?.Dispose();
            foreach (ExtractedElementGeometry insulation in insulationGeometries)
            {
                insulation.Dispose();
            }
        }
    }

    public static Box3D? MeasureTask(FamilyInstance task, Transform toOpening)
    {
        using ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(task);
        return ClashGeometryBounds.MeasureSolids(geometry.Solids, toOpening);
    }

    /// <summary>Round cut contour: circles inscribed in the box faces at both depths plus four connecting lines.</summary>
    public static OverlaySegment[] BuildPreviewCylinderSegments(Transform frame, Box3D box)
    {
        const int sides = 32;
        double radius = (box.MaxX - box.MinX) / 2;
        double centerX = (box.MinX + box.MaxX) / 2;
        double centerY = (box.MinY + box.MaxY) / 2;
        XYZ[] near = new XYZ[sides];
        XYZ[] far = new XYZ[sides];
        for (int i = 0; i < sides; i++)
        {
            double angle = 2 * Math.PI * i / sides;
            double x = centerX + radius * Math.Cos(angle);
            double y = centerY + radius * Math.Sin(angle);
            near[i] = frame.OfPoint(new XYZ(x, y, box.MinZ));
            far[i] = frame.OfPoint(new XYZ(x, y, box.MaxZ));
        }

        var segments = new OverlaySegment[sides * 2 + 4];
        for (int i = 0; i < sides; i++)
        {
            segments[2 * i] = new OverlaySegment(near[i], near[(i + 1) % sides], OverlaySegmentKind.OpeningPreview);
            segments[2 * i + 1] = new OverlaySegment(far[i], far[(i + 1) % sides], OverlaySegmentKind.OpeningPreview);
        }
        for (int i = 0; i < 4; i++)
        {
            segments[sides * 2 + i] = new OverlaySegment(near[i * sides / 4], far[i * sides / 4], OverlaySegmentKind.OpeningPreview);
        }
        return segments;
    }

    public static OverlaySegment[] BuildPreviewBoxSegments(Transform frame, Box3D box)
    {
        XYZ p000 = frame.OfPoint(new XYZ(box.MinX, box.MinY, box.MinZ));
        XYZ p100 = frame.OfPoint(new XYZ(box.MaxX, box.MinY, box.MinZ));
        XYZ p010 = frame.OfPoint(new XYZ(box.MinX, box.MaxY, box.MinZ));
        XYZ p110 = frame.OfPoint(new XYZ(box.MaxX, box.MaxY, box.MinZ));
        XYZ p001 = frame.OfPoint(new XYZ(box.MinX, box.MinY, box.MaxZ));
        XYZ p101 = frame.OfPoint(new XYZ(box.MaxX, box.MinY, box.MaxZ));
        XYZ p011 = frame.OfPoint(new XYZ(box.MinX, box.MaxY, box.MaxZ));
        XYZ p111 = frame.OfPoint(new XYZ(box.MaxX, box.MaxY, box.MaxZ));

        return
        [
            new OverlaySegment(p000, p100, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p100, p110, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p110, p010, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p010, p000, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p001, p101, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p101, p111, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p111, p011, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p011, p001, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p000, p001, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p100, p101, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p110, p111, OverlaySegmentKind.OpeningPreview),
            new OverlaySegment(p010, p011, OverlaySegmentKind.OpeningPreview),
        ];
    }

    public static Outline BuildSearchOutline(Transform frame, Box3D box, double marginFeet)
    {
        Box3D expanded = box.Expand(marginFeet);
        XYZ[] corners =
        [
            frame.OfPoint(new XYZ(expanded.MinX, expanded.MinY, expanded.MinZ)),
            frame.OfPoint(new XYZ(expanded.MaxX, expanded.MinY, expanded.MinZ)),
            frame.OfPoint(new XYZ(expanded.MinX, expanded.MaxY, expanded.MinZ)),
            frame.OfPoint(new XYZ(expanded.MaxX, expanded.MaxY, expanded.MinZ)),
            frame.OfPoint(new XYZ(expanded.MinX, expanded.MinY, expanded.MaxZ)),
            frame.OfPoint(new XYZ(expanded.MaxX, expanded.MinY, expanded.MaxZ)),
            frame.OfPoint(new XYZ(expanded.MinX, expanded.MaxY, expanded.MaxZ)),
            frame.OfPoint(new XYZ(expanded.MaxX, expanded.MaxY, expanded.MaxZ)),
        ];

        Span<(double X, double Y, double Z)> points = stackalloc (double, double, double)[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            points[i] = (corners[i].X, corners[i].Y, corners[i].Z);
        }
        Box3D world = Box3D.FromPoints(points);
        return new Outline(new XYZ(world.MinX, world.MinY, world.MinZ), new XYZ(world.MaxX, world.MaxY, world.MaxZ));
    }

    public static string? CheckHostBoundsWarning(Box3D? hostBoxInFrame, Box3D sizedBox)
    {
        if (hostBoxInFrame is not { } hostBox)
        {
            return null;
        }

        bool exceeds = sizedBox.MinX < hostBox.MinX - Tolerance
            || sizedBox.MaxX > hostBox.MaxX + Tolerance
            || sizedBox.MinY < hostBox.MinY - Tolerance
            || sizedBox.MaxY > hostBox.MaxY + Tolerance;
        return exceeds ? "выходит за край конструкции" : null;
    }

    private static bool HasSolidIntersection(IReadOnlyList<Solid> sourceSolids, IReadOnlyList<Solid> hostSolids)
    {
        (List<Solid> intersections, _) = ClashGeometryExtractor.TryComputeSolidIntersections(sourceSolids, hostSolids);
        try
        {
            return intersections.Any(solid => Math.Abs(solid.Volume) > MinimumIntersectionVolume);
        }
        finally
        {
            foreach (Solid intersection in intersections)
            {
                intersection.Dispose();
            }
        }
    }

    private static void CollectInsulationSolids(ClashOpeningElement source, List<Solid> targetSolids, List<ExtractedElementGeometry> tracked)
    {
        ICollection<ElementId> insulationIds = InsulationLiningBase.GetInsulationIds(source.Element.Document, source.Element.Id);
        if (insulationIds.Count == 0)
        {
            return;
        }

        Document sourceDoc = source.Element.Document;
        foreach (ElementId insulationId in insulationIds)
        {
            if (insulationId.ToElement<Element>(sourceDoc) is not { } insulation)
            {
                continue;
            }
            ExtractedElementGeometry extracted = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(insulation, source.ToProject);
            tracked.Add(extracted);
            foreach (Solid solid in extracted.Solids)
            {
                if (Math.Abs(solid.Volume) > MinimumIntersectionVolume)
                {
                    targetSolids.Add(solid);
                }
            }
        }
    }

    private static Box3D? MeasureClippedSolids(IReadOnlyList<Solid> solids, Plane lower, Plane upper, Transform toOpening)
    {
        var clippedSolids = new List<Solid>();
        try
        {
            foreach (Solid solid in solids)
            {
                try
                {
                    using Solid above = BooleanOperationsUtils.CutWithHalfSpace(solid, lower);
                    if (above.Faces.Size == 0)
                    {
                        continue;
                    }

                    Solid clipped = BooleanOperationsUtils.CutWithHalfSpace(above, upper);
                    if (clipped.Faces.Size > 0)
                    {
                        clippedSolids.Add(clipped);
                    }
                    else
                    {
                        clipped.Dispose();
                    }
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                {
                    _logger.LogDebug(ex, "Half-space clip failed for solid during opening sizing; falling back to unclipped bounds");
                    return ClashGeometryBounds.MeasureSolids(solids, toOpening, MinimumIntersectionVolume);
                }
            }
            return ClashGeometryBounds.MeasureSolids(clippedSolids, toOpening, MinimumIntersectionVolume);
        }
        finally
        {
            foreach (Solid solid in clippedSolids)
            {
                solid.Dispose();
            }
        }
    }

    private static double ReadFaceDepth(HostObject host, IList<Reference> faces, Transform? toProject, XYZ normal)
    {
        double? depth = null;
        foreach (Reference reference in faces)
        {
            if (host.GetGeometryObjectFromReference(reference) is not PlanarFace face)
            {
                depth = null;
                break;
            }

            using (face)
            {
                XYZ faceNormal = toProject?.OfVector(face.FaceNormal) ?? face.FaceNormal;
                XYZ origin = toProject?.OfPoint(face.Origin) ?? face.Origin;
                double distance = normal.DotProduct(origin);
                if (faceNormal.Normalize().CrossProduct(normal).GetLength() > Tolerance
                    || depth is { } previous && Math.Abs(previous - distance) > Tolerance)
                {
                    depth = null;
                    break;
                }
                depth = distance;
            }
        }
        return depth ?? throw new ClashOpeningException("Для задания нужны две плоские параллельные грани стены или горизонтального перекрытия.");
    }

    private static void RequireSolids(ExtractedElementGeometry geometry) =>
        RequireValidSolids(geometry.Solids, geometry.Meshes.Count > 0);
}

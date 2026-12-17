using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningElement(Element Element, RevitLinkInstance? Link = null, Transform? ToProject = null)
{
    public string Key => Link is null ? Element.UniqueId : $"{Link.UniqueId}/{Element.UniqueId}";

    // An opening is made for the service itself; MeasureSource adds its insulation to the size.
    public ClashOpeningElement ForOpening() =>
        Element is InsulationLiningBase layer && layer.HostElementId.ToElementOrDefault(Element.Document) is { } host
            ? this with { Element = host }
            : this;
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
                throw new ClashOpeningException("Нужна прямая вертикальная стена.");
            }

            XYZ exterior = host.ToProject?.OfVector(wall.Orientation) ?? wall.Orientation;
            exterior = exterior.Normalize();
            if (Math.Abs(exterior.Z) > Tolerance)
            {
                throw new ClashOpeningException("Нужна вертикальная стена.");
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
            throw new ClashOpeningException("Не определена толщина конструкции.");
        }
        return (Math.Min(first, second), Math.Max(first, second));
    }

    // shortcut: a stack is searched within 1 m of the host faces, so a deeper one is cut short; raise it when a real model needs it.
    private const double AdjoiningSearchMm = 1000;

    /// <summary>
    /// The depths of the walls or slabs of the host's kind whose boxes overlap the sources' box in the opening plane and sit
    /// near the host through the depth, for <see cref="ClashOpeningSizing.MergeAdjoining"/> to pick the ones that adjoin it.
    /// A host that cannot be measured (curved, sloped, not basic, turned) is left out.
    /// </summary>
    public static List<(double Min, double Max)> FindAdjoiningDepths(
        ClashOpeningElement host, Transform frame, (double Min, double Max) depth, IEnumerable<ClashOpeningElement> sources)
    {
        using Transform toOpening = frame.Inverse;
        Box3D? union = null;
        foreach (ClashOpeningElement source in sources)
        {
            if (BoxInFrame(source.Element, toOpening, source.ToProject) is { } box)
            {
                union = union is { } current ? current.Union(box) : box;
            }
        }
        var depths = new List<(double Min, double Max)>();
        if (union is not { } reach)
        {
            return depths;
        }

        // The search runs in the host's own document: a linked host is looked up through the link's axes.
        using Transform? toDocument = host.ToProject?.Inverse;
        using Transform? documentFrame = toDocument?.Multiply(frame);
        using Transform? hostToFrame = host.ToProject is null ? null : toOpening.Multiply(host.ToProject);
        double searchFeet = UnitManager.MmToFoot(AdjoiningSearchMm);
        using Outline outline = BuildSearchOutline(
            documentFrame ?? frame, new Box3D(reach.MinX, reach.MinY, depth.Min - searchFeet, reach.MaxX, reach.MaxY, depth.Max + searchFeet), 0);
        using var nearby = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(host.Element.Document);
        List<string> unreadable = [];
        foreach (Element element in collector.OfClass(host.Element is Wall ? typeof(Wall) : typeof(Floor)).WherePasses(nearby))
        {
            if (element.Id == host.Element.Id
                || !ClashOpeningSearch.IsInCurrentContext(element)
                || !IsParallelHost(element, host.ToProject, frame)
                || ClashGeometryExtractor.TryGetHostBox(element, hostToFrame ?? toOpening) is not { } box
                || box.MinX > reach.MaxX - Tolerance || box.MaxX < reach.MinX + Tolerance
                || box.MinY > reach.MaxY - Tolerance || box.MaxY < reach.MinY + Tolerance)
            {
                continue;
            }
            try
            {
                depths.Add(MeasureHostDepth(host with { Element = element }, frame));
            }
            catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                unreadable.Add($"{ElementIdHelper.GetRaw(element.Id)} ({ex.Message})");
            }
        }
        if (unreadable.Count > 0)
        {
            // Without this line a neighbour that was left out leaves no trace of why the depth did not widen.
            _logger.LogInformation("Host {Id}: adjoining hosts not measured: {Unreadable}",
                ElementIdHelper.GetRaw(host.Element.Id), string.Join("; ", unreadable));
        }
        return depths;
    }

    // What MeasureHostDepth can read without throwing: a straight basic wall facing the host's way, or any slab.
    private static bool IsParallelHost(Element element, Transform? toProject, Transform frame)
    {
        if (element is not Wall wall)
        {
            return true;
        }
        if (wall.WallType.Kind != WallKind.Basic || wall.Location is not LocationCurve { Curve: Line })
        {
            return false;
        }
        XYZ orientation = toProject?.OfVector(wall.Orientation) ?? wall.Orientation;
        return orientation.CrossProduct(frame.BasisZ).GetLength() <= Tolerance;
    }

    private static Box3D? BoxInFrame(Element element, Transform toOpening, Transform? toProject)
    {
        if (toProject is null)
        {
            return ClashGeometryExtractor.TryGetHostBox(element, toOpening);
        }
        using Transform toFrame = toOpening.Multiply(toProject);
        return ClashGeometryExtractor.TryGetHostBox(element, toFrame);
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
            throw new ClashOpeningException("Нет объёмной геометрии элементов.");
        }
    }

    public static Box3D MeasureSource(ClashOpeningElement source, SourceMeasurementContext context)
    {
        if (context.HostSolids.Count == 0)
        {
            throw new ClashOpeningException("Нет объёмной геометрии элементов.");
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
                throw new ClashOpeningException("Нет объёмного пересечения элементов.");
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
                : throw new ClashOpeningException("Не удалось измерить элемент.");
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
            if (insulationId.ToElementOrDefault(sourceDoc) is not { } insulation)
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
        return depth ?? throw new ClashOpeningException("Нужны параллельные грани стены или плиты.");
    }

    private static void RequireSolids(ExtractedElementGeometry geometry) =>
        RequireValidSolids(geometry.Solids, geometry.Meshes.Count > 0);
}

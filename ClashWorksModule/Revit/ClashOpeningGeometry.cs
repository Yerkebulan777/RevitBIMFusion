using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed record ClashOpeningElement(Element Element, RevitLinkInstance? Link = null, Transform? ToProject = null)
{
    public string Key => Link is null ? Element.UniqueId : $"{Link.UniqueId}/{Element.UniqueId}";

    // Only for a blocking pipe at the reported point. Never create a new opening for this substitute.
    public Element[]? BlockingPipes { get; init; }
    public ClashPointGeometry? PointGeometry { get; init; }

    /// <summary>True when the report named the insulation or lining and this is the service under it.</summary>
    public bool FromLayer { get; init; }

    /// <summary>A direction of the element in the coordinates of the active model.</summary>
    public XYZ ToProjectVector(XYZ vector) => ToProject?.OfVector(vector) ?? vector;

    /// <summary>The direction of a straight run; null for anything else.</summary>
    public XYZ? RunAxis() =>
        Element is MEPCurve { Location: LocationCurve { Curve: Line line } } ? ToProjectVector(line.Direction) : null;

    /// <summary>The axis of a straight run, or where the ends of a fitting or accessory point; empty when neither is known.</summary>
    public XYZ[] ServiceDirections()
    {
        if (RunAxis() is { } axis)
        {
            return [axis];
        }
        if (Element is not FamilyInstance { MEPModel.ConnectorManager: { } manager })
        {
            return [];
        }
        return [.. manager.Connectors.Cast<Connector>()
            .Where(end => end.ConnectorType == ConnectorType.End && end.Domain is Domain.DomainHvac or Domain.DomainPiping)
            .Select(EndDirection)];
    }

    /// <summary>The direction of one side of the section of a rectangular or oval run, a duct or a cable tray; null for anything else.</summary>
    public XYZ? SectionSide()
    {
        if (Element is not MEPCurve { ConnectorManager: { } manager }
            || manager.Connectors.Cast<Connector>().FirstOrDefault(candidate => candidate.ConnectorType == ConnectorType.End
                && candidate.Shape is ConnectorProfileType.Rectangular or ConnectorProfileType.Oval) is not { } end)
        {
            return null;
        }
        using Transform system = end.CoordinateSystem;
        return ToProjectVector(system.BasisX);
    }

    private XYZ EndDirection(Connector end)
    {
        using Transform system = end.CoordinateSystem;
        return ToProjectVector(system.BasisZ);
    }

    // An opening is made for the service itself; MeasureSource adds its insulation to the size.
    public ClashOpeningElement ForOpening() =>
        Element is InsulationLiningBase layer && layer.HostElementId.ToElementOrDefault(Element.Document) is { } host
            ? this with { Element = host, FromLayer = true }
            : this;
}

internal sealed record PreExtractedClashSolids(
    Element FirstElement,
    IReadOnlyList<Solid> FirstSolids,
    bool FirstHasMeshes,
    Element SecondElement,
    IReadOnlyList<Solid> SecondSolids,
    bool SecondHasMeshes,
    bool? HasSolidIntersection)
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

/// <summary>
/// <c>OwnOpenings</c>: what ClashWorks already cut in the host. Running through one, it no longer meets the host's solids.
/// </summary>
internal sealed record SourceMeasurementContext(
    ClashOpeningServiceKind ServiceKind,
    Transform Frame,
    (double Min, double Max) Depth,
    IReadOnlyList<Solid> HostSolids,
    IReadOnlyList<Solid>? PreExtractedSourceSolids = null,
    bool PreExtractedSourceHasMeshes = false,
    bool? PreComputedIntersection = null,
    IReadOnlyList<Box3D>? OwnOpenings = null);

// Keep the placement identity, never a transform owned by the completed check.
internal sealed record BlockingPair(Element First, Element Second, RevitLinkInstance? Link, string? Reason = null);

internal sealed class ClashOpeningException : InvalidOperationException
{
    public BlockingPair? Pair { get; init; }

    public ClashOpeningException()
    {
    }

    public ClashOpeningException(string message) : base(message)
    {
    }

    public ClashOpeningException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public ClashOpeningException(ClashOpeningRefusal refusal) : base(refusal.Message)
    {
        Kind = refusal.Kind;
    }

    /// <summary>The rule that refused, when one did.</summary>
    public ClashOpeningRefusalKind Kind { get; init; }

    /// <summary>
    /// What the log adds to the message: the measurements and state that explain the rejection. Never shown to the user.
    /// </summary>
    public string? Details { get; init; }

    /// <summary>The rules forbid an opening for this clash: it goes to «Активн.».</summary>
    public bool Forbidden => Kind == ClashOpeningRefusalKind.Forbidden;

    /// <summary>The elements no longer meet: the clash counts as solved, whatever the report says.</summary>
    public bool NoIntersection => Kind == ClashOpeningRefusalKind.NoIntersection;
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
            // The bundled opening task is equipment too; real equipment has connectors.
            case (long)BuiltInCategory.OST_MechanicalEquipment
                when HasConnectors(element):
                kind = ClashOpeningServiceKind.Equipment;
                return true;
            // Without connectors it is a task of the link. Those of this model are our own tasks and openings.
            case (long)BuiltInCategory.OST_MechanicalEquipment or (long)BuiltInCategory.OST_GenericModel
                when element.Document.IsLinked && !HasConnectors(element):
                kind = ClashOpeningServiceKind.Task;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static bool HasConnectors(Element element) =>
        element is FamilyInstance { MEPModel.ConnectorManager.Connectors.Size: > 0 };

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

            XYZ exterior = host.ToProjectVector(wall.Orientation).Normalize();
            if (Math.Abs(exterior.Z) > Tolerance)
            {
                throw new ClashOpeningException("Нужна вертикальная стена.");
            }
            normal = PlanarMath.Flatten(exterior).Normalize();
            width = XYZ.BasisZ.CrossProduct(normal);
        }
        else if (source.Element is FamilyInstance family)
        {
            XYZ hand = source.ToProjectVector(family.HandOrientation);
            var horizontal = PlanarMath.Flatten(hand);
            if (horizontal.GetLength() > Tolerance)
            {
                width = horizontal.Normalize();
            }
        }
        else if (source.RunAxis() is { } direction)
        {
            // A rectangular run turns the opening by its section, however it leans; a round one by its direction in plan.
            // A section side standing upright has no direction in plan, the run has.
            XYZ across = PlanarMath.Flatten(source.SectionSide() ?? direction);
            XYZ horizontal = across.GetLength() > Tolerance ? across : PlanarMath.Flatten(direction);
            if (horizontal.GetLength() > Tolerance)
            {
                // shortcut: only the first clash's source sets the axes; a turned run selected after others is boxed in theirs.
                (double x, double y) = ClashOpeningDecision.SideNearestX(horizontal.X, horizontal.Y);
                width = new XYZ(x, y, 0).Normalize();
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
        (IList<Reference> firstSide, IList<Reference> secondSide) = HostFaces(hostObject);

        double first = ReadFaceDepth(hostObject, firstSide, host.ToProject, frame.BasisZ);
        double second = ReadFaceDepth(hostObject, secondSide, host.ToProject, frame.BasisZ);
        if (Math.Abs(first - second) <= Tolerance)
        {
            throw new ClashOpeningException("Толщина конструкции не определена.");
        }
        return (Math.Min(first, second), Math.Max(first, second));
    }

    private static (IList<Reference> First, IList<Reference> Second) HostFaces(HostObject host) =>
        host is Wall
            ? (HostObjectUtils.GetSideFaces(host, ShellLayerType.Exterior), HostObjectUtils.GetSideFaces(host, ShellLayerType.Interior))
            : (HostObjectUtils.GetTopFaces(host), HostObjectUtils.GetBottomFaces(host));

    /// <summary>
    /// The outer contours of the host in the opening axes, one per measured side: both sides of a wall, which differ in
    /// length at a corner; the top of a slab. Inner loops (windows, openings) are not edges. A door standing on the wall's
    /// base cuts the outer contour, so its jambs count.
    /// </summary>
    public static ClashPlanEdge[][] MeasureHostEdges(ClashOpeningElement host, Transform frame)
    {
        var hostObject = (HostObject)host.Element;
        (IList<Reference> first, IList<Reference> second) = HostFaces(hostObject);
        using Transform toOpening = frame.Inverse;
        return hostObject is Wall ? [Contour(first), Contour(second)] : [Contour(first)];

        ClashPlanEdge[] Contour(IList<Reference> faces)
        {
            List<ClashPlanEdge> edges = [];
            foreach (Reference reference in faces)
            {
                using PlanarFace face = hostObject.GetGeometryObjectFromReference(reference) as PlanarFace ?? throw Unmeasured();
                IEnumerable<IReadOnlyList<(XYZ Start, XYZ End)>> loops = face.GetEdgesAsCurveLoops().Select(Segments);
                IReadOnlyList<(XYZ Start, XYZ End)> outer = SlabEdgeGaps.LargestLoop(loops) ?? throw Unmeasured();
                edges.AddRange(outer.Select(segment => new ClashPlanEdge((segment.Start.X, segment.Start.Y), (segment.End.X, segment.End.Y))));
            }
            return edges.Count > 0 ? [.. edges] : throw Unmeasured();
        }

        IReadOnlyList<(XYZ Start, XYZ End)> Segments(CurveLoop loop) =>
            [.. loop.SelectMany(curve => CurveHelper.TessellateSegments(curve, 0)).Select(segment => (Place(segment.Start), Place(segment.End)))];

        XYZ Place(XYZ point) => toOpening.OfPoint(host.ToProject?.OfPoint(point) ?? point);

        static ClashOpeningException Unmeasured() => new("Края конструкции не измерены.");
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
            throw new ClashOpeningException("У элементов нет объёма.");
        }
    }

    public static Box3D MeasureSource(ClashOpeningElement source, SourceMeasurementContext context)
    {
        Box3D? body = MeasureBody(source, context, out bool meetsHost);
        bool standsInOwn = body is { } standing
            && ClashOpeningDecision.ShouldRecheckThroughOwnOpening(context.ServiceKind, standing, context.OwnOpenings);
        if (!meetsHost && !standsInOwn)
        {
            throw new ClashOpeningException(ClashOpeningRefusal.NoIntersection);
        }
        return body ?? throw new ClashOpeningException("Элемент не измерен.");
    }

    /// <summary>The box of a service with its insulation between the host faces; null when nothing of it is there.</summary>
    public static Box3D? MeasureBody(ClashOpeningElement source, SourceMeasurementContext context, out bool meetsHost, Func<Box3D, bool>? shouldCheckHost = null)
    {
        if (context.HostSolids.Count == 0)
        {
            throw new ClashOpeningException("У элементов нет объёма.");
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

            using Transform toOpening = context.Frame.Inverse;
            using Plane lower = Plane.CreateByNormalAndOrigin(context.Frame.BasisZ, context.Frame.BasisZ * context.Depth.Min);
            using Plane upper = Plane.CreateByNormalAndOrigin(-context.Frame.BasisZ, context.Frame.BasisZ * context.Depth.Max);
            // Use the full body for fittings. For a run, keep its full section between the host faces.
            Box3D? bounds = source.Element is MEPCurve
                ? MeasureClippedSolids(sourceSolids, lower, upper, context.Depth, toOpening)
                : ClashGeometryBounds.MeasureSolids(sourceSolids, toOpening, MinimumIntersectionVolume);

            if (bounds is not { } result || result.MaxX - result.MinX <= Tolerance || result.MaxY - result.MinY <= Tolerance)
            {
                meetsHost = false;
                return null;
            }
            if (shouldCheckHost is not null && !shouldCheckHost(result))
            {
                meetsHost = false;
                return result;
            }

            meetsHost = context.PreComputedIntersection == true;
            if (!meetsHost)
            {
                IReadOnlyList<Solid> solidsToCheck = context.PreComputedIntersection == false
                    ? insulationSolids
                    : sourceSolids;
                meetsHost = solidsToCheck.Count > 0 && HasSolidIntersection(solidsToCheck, context.HostSolids);
            }
            return result;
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

        Box3D world = Box3D.FromPoints([.. corners.Select(corner => (corner.X, corner.Y, corner.Z))]);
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

    public static bool TryIntersectsHost(IReadOnlyList<Solid> sourceSolids, IReadOnlyList<Solid> hostSolids)
    {
        using var result = ClashGeometryExtractor.TryComputeSolidIntersections(sourceSolids, hostSolids);
        return result.Intersects == true;
    }

    private static bool HasSolidIntersection(IReadOnlyList<Solid> sourceSolids, IReadOnlyList<Solid> hostSolids)
    {
        using var result = ClashGeometryExtractor.TryComputeSolidIntersections(sourceSolids, hostSolids);
        return result.Intersects ?? throw new ClashOpeningException("Пересечение не проверено.", result.Error!)
        {
            Details = result.Error!.Message,
        };
    }

    private static void CollectInsulationSolids(ClashOpeningElement source, List<Solid> targetSolids, List<ExtractedElementGeometry> tracked)
    {
        ICollection<ElementId> insulationIds = ClashElementColorizer.GetInsulationIds(source.Element);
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
            ExtractedElementGeometry extracted;
            if (source.PointGeometry is { } point && source.Link is { } link)
            {
                extracted = point.Linked(new LinkedClashElement(link, insulation, source.ToProject!));
            }
            else
            {
                extracted = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(insulation, source.ToProject);
                tracked.Add(extracted);
            }
            foreach (Solid solid in extracted.Solids)
            {
                if (Math.Abs(solid.Volume) > MinimumIntersectionVolume)
                {
                    targetSolids.Add(solid);
                }
            }
        }
    }

    private static Box3D? MeasureClippedSolids(
        IReadOnlyList<Solid> solids, Plane lower, Plane upper, (double Min, double Max) depth, Transform toOpening)
    {
        var clippedSolids = new List<Solid>();
        try
        {
            foreach (Solid solid in solids)
            {
                try
                {
                    using Solid? above = BooleanOperationsUtils.CutWithHalfSpace(solid, lower);
                    if (above is { Faces.Size: 0 })
                    {
                        continue;
                    }
                    if (above is not null && BooleanOperationsUtils.CutWithHalfSpace(above, upper) is { } clipped)
                    {
                        clippedSolids.Add(clipped);
                        continue;
                    }

                    // Undocumented: a cut can return null. It means "nothing left" only for a solid outside the host faces.
                    if (ClashGeometryBounds.FromSolid(solid, toOpening) is { } box
                        && ClashOpeningDecision.LiesOutside(box, depth, UnitManager.MmToFoot(1)))
                    {
                        continue;
                    }
                    _logger.LogWarning("Half-space clip returned nothing for a solid between the host faces; falling back to unclipped bounds");
                    return ClashGeometryBounds.MeasureSolids(solids, toOpening, MinimumIntersectionVolume);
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
        return depth ?? throw new ClashOpeningException("Грани стены или плиты не параллельны.");
    }

    private static void RequireSolids(ExtractedElementGeometry geometry) =>
        RequireValidSolids(geometry.Solids, geometry.Meshes.Count > 0);
}

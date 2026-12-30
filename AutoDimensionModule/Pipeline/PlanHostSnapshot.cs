using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Perimeter;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Pipeline;

internal sealed class PlanHostSnapshot : IDisposable
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    private const double HostCellFt = 10;

    private const double SectionGapFt = 0.005;

    internal readonly record struct Host(
        ElementId Id,
        BoundingBoxXYZ ViewBox,
        Outline Section,
        IReadOnlyList<RoomBoundaryWallProbe.WallAxis> WallAxes,
        Curve? LocationCurve,
        XYZ? LocationPoint,
        bool IsWall,
        IReadOnlyList<ElementId>? Absorbed = null);

    private sealed record HostFootprints(LabelQuad[] Solid, LabelQuad[] OpeningAxes);

    private readonly PlanXyIndex _index;
    private IReadOnlyDictionary<long, XYZ>? _wallDirections;
    private readonly View _view;
    private readonly HostFootprints?[] _footprints;
    private readonly Solid[]?[] _solids;
    private readonly List<GeometryElement> _owned = [];

    private PlanHostSnapshot(IReadOnlyList<Host> hosts, double cutElevation, PlanXyIndex index, View view, XYZ? visibleWallCenter)
    {
        Hosts = hosts;
        CutElevation = cutElevation;
        VisibleWallCenter = visibleWallCenter;
        _index = index;
        _view = view;
        _footprints = new HostFootprints?[hosts.Count];
        _solids = new Solid[hosts.Count][];
    }

    internal IReadOnlyList<Host> Hosts { get; }

    internal IReadOnlyDictionary<long, XYZ> WallDirections => _wallDirections ??= CollectWallDirections();

    internal double CutElevation { get; }

    internal XYZ? VisibleWallCenter { get; }

    public void Dispose()
    {
        foreach (GeometryElement geometry in _owned)
        {
            geometry.Dispose();
        }
    }

    /// <param name="merge">Short walls dropped into their longer neighbours (<see cref="WallStubMerge"/>); null keeps every wall.</param>
    internal static PlanHostSnapshot CaptureVisibleHosts(ViewPlan view, double cutElevation, bool includeThinWalls = false, WallStubMerge.Plan? merge = null)
    {
        merge ??= WallStubMerge.Plan.Empty;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var hosts = new List<Host>();
        double minWallX = double.PositiveInfinity;
        double minWallY = double.PositiveInfinity;
        double maxWallX = double.NegativeInfinity;
        double maxWallY = double.NegativeInfinity;
        foreach (Element element in ViewHelper.CollectInView(view, HostCategories))
        {
            BoundingBoxXYZ? viewBox = element.get_BoundingBox(view);
            if (viewBox is null)
            {
                continue;
            }

            XYZ min = viewBox.Min;
            XYZ max = viewBox.Max;
            if (element is Wall wall)
            {
                minWallX = Math.Min(minWallX, min.X);
                minWallY = Math.Min(minWallY, min.Y);
                maxWallX = Math.Max(maxWallX, max.X);
                maxWallY = Math.Max(maxWallY, max.Y);
                if ((!includeThinWalls && BoundaryWeightResolver.IsThinWall(wall)) || merge.IsRemoved(wall.Id))
                {
                    continue;
                }
            }

            Curve? locationCurve = (element.Location as LocationCurve)?.Curve;
            ElementId[]? absorbed = null;
            if (merge.TryGetKeeper(element.Id, out WallStubMerge.Keeper keeper))
            {
                locationCurve = merge.AxisFor(element.Id, locationCurve);
                absorbed = [.. keeper.Absorbed.Select(ElementIdHelper.Create)];
                foreach (ElementId id in absorbed)
                {
                    if (view.Document.GetElement(id)?.get_BoundingBox(view) is BoundingBoxXYZ part)
                    {
                        min = new XYZ(Math.Min(min.X, part.Min.X), Math.Min(min.Y, part.Min.Y), Math.Min(min.Z, part.Min.Z));
                        max = new XYZ(Math.Max(max.X, part.Max.X), Math.Max(max.Y, part.Max.Y), Math.Max(max.Z, part.Max.Z));
                    }
                }

                viewBox = new BoundingBoxXYZ { Min = min, Max = max };
            }

            bool isWall = element is Wall;
            IReadOnlyList<RoomBoundaryWallProbe.WallAxis> axes = element switch
            {
                Wall => CollectCurveAxes(locationCurve, shortCurveTolerance, cutElevation),
                FamilyInstance column => CollectColumnAxes(column, locationCurve, shortCurveTolerance, cutElevation),
                _ => [],
            };
            Outline section = PlanOutline.CreateFromBounds(min.X, min.Y, max.X, max.Y, cutElevation);
            hosts.Add(new Host(
                element.Id,
                viewBox,
                section,
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall,
                absorbed));
        }

        var index = new PlanXyIndex(HostCellFt);
        for (int i = 0; i < hosts.Count; i++)
        {
            Outline section = hosts[i].Section;
            index.Add(
                i,
                XyBox.FromCorners(
                    section.MinimumPoint.X,
                    section.MinimumPoint.Y,
                    section.MaximumPoint.X,
                    section.MaximumPoint.Y));
        }

        XYZ? visibleWallCenter = double.IsPositiveInfinity(minWallX)
            ? null : new XYZ((minWallX + maxWallX) / 2, (minWallY + maxWallY) / 2, cutElevation);
        var snapshot = new PlanHostSnapshot(hosts, cutElevation, index, view, visibleWallCenter);
        for (int i = 0; i < hosts.Count; i++)
        {
            snapshot._footprints[i] ??= snapshot.GetHostFootprints(i);
        }

        return snapshot;
    }


    internal IReadOnlyList<long> CollectOutlineIds(RoomLineCornerJoin.AxisSpan line, double pad)
    {
        if (pad <= 1e-9)
        {
            return [];
        }

        Outline area = PlanOutline.CreateAroundLine(
            RoomLineCornerJoin.GetPointAt(line, line.AlongMin, CutElevation),
            RoomLineCornerJoin.GetPointAt(line, line.AlongMax, CutElevation),
            pad,
            pad,
            CutElevation);
        var ids = new SortedSet<long>();
        VisitIntersecting(area, host =>
        {
            if (host.Id != ElementId.InvalidElementId && IntersectsRelevantHost(host, area, line.Direction))
            {
                _ = ids.Add(ElementIdHelper.GetRaw(host.Id));
            }

            return true;
        });

        return [.. ids];
    }

    private Dictionary<long, XYZ> CollectWallDirections()
    {
        var directions = new Dictionary<long, XYZ>();
        foreach (Host host in Hosts)
        {
            if (host.IsWall && host.LocationCurve is Line axis)
            {
                directions[ElementIdHelper.GetRaw(host.Id)] = axis.Direction;
            }
        }

        return directions;
    }

    internal HashSet<long> CollectCrossingHostIds(Line segment)
    {
        var ids = new HashSet<long>();
        double minOverlap = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        using var options = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XyBox area = XyBox.FromUnordered(start.X, start.Y, end.X, end.Y);
        _index.Visit(area, index =>
        {
            if (IntersectsHostSolids(index, segment, options, minOverlap))
            {
                ids.Add(ElementIdHelper.GetRaw(Hosts[index].Id));
                ids.UnionWith((Hosts[index].Absorbed ?? []).Select(ElementIdHelper.GetRaw));
            }
        });

        return ids;
    }

    private bool IntersectsHostSolids(int index, Line segment, SolidCurveIntersectionOptions options, double minOverlap)
    {
        double length = 0;
        foreach (Solid solid in GetHostSolids(index))
        {
            try
            {
                using SolidCurveIntersection hits = solid.IntersectWithCurve(segment, options);
                for (int i = 0; i < hits.SegmentCount; i++)
                {
                    using Curve part = hits.GetCurveSegment(i);
                    length += part.Length;
                }
            }
            catch (Exception ex) when (IsDeadGeometry(ex))
            {
                continue;
            }

            if (length > minOverlap)
            {
                return true;
            }
        }

        return false;
    }

    private Solid[] GetHostSolids(int index) => _solids[index] ??= LoadSolids(index);

    internal void DropSolids()
    {
        foreach (GeometryElement geometry in _owned)
        {
            geometry.Dispose();
        }

        _owned.Clear();
        Array.Clear(_solids, 0, _solids.Length);
    }

    private Solid[] LoadSolids(int index)
    {
        var solids = new List<Solid>();
        using var options = new Options();
        ElementId[] ids = [Hosts[index].Id, .. Hosts[index].Absorbed ?? []];
        foreach (ElementId id in ids)
        {
            GeometryElement? geometry = _view.Document.GetElement(id)?.get_Geometry(options);
            if (geometry is not null)
            {
                _owned.Add(geometry);
                CollectSolids(geometry, solids);
            }
        }

        return [.. solids];
    }

    private void CollectSolids(GeometryElement geometry, List<Solid> solids)
    {
        foreach (GeometryObject item in geometry)
        {
            switch (item)
            {
                case Solid solid:
                    try
                    {
                        if (solid.Volume > 0)
                        {
                            solids.Add(solid);
                        }
                    }
                    catch (Exception ex) when (IsDeadGeometry(ex))
                    {
                    }

                    break;
                case GeometryInstance instance:
                    GeometryElement inner;
                    try
                    {
                        inner = instance.GetInstanceGeometry();
                    }
                    catch (Exception ex) when (IsDeadGeometry(ex))
                    {
                        break;
                    }

                    _owned.Add(inner);
                    CollectSolids(inner, solids);
                    break;
            }
        }
    }

    internal void VisitIntersecting(Outline area, Func<Host, bool> visitor)
    {
        XYZ min = area.MinimumPoint;
        XYZ max = area.MaximumPoint;
        _ = _index.Visit(
            XyBox.FromCorners(min.X, min.Y, max.X, max.Y),
            index => visitor(Hosts[index]));
    }

    internal List<LabelObstacle> CollectObstacles(XYZ dimensionDirection)
    {
        var obstacles = new List<LabelObstacle>();
        foreach ((Host host, LabelQuad frame) in EnumerateFootprints(dimensionDirection))
        {
            obstacles.Add(new LabelObstacle(frame, $"{(host.IsWall ? "wall" : "column")} ElementId={host.Id}"));
        }

        return obstacles;
    }

    /// <summary>
    /// Every visible wall (oblique ones too) and column footprint, tagged with the raw host id;
    /// Crossing is true for a wall perpendicular to the dimension direction.
    /// </summary>
    internal List<(long HostId, LabelQuad Frame, bool Crossing)> CollectHostFrames(XYZ dimensionDirection)
        => [.. EnumerateFootprints(dimensionDirection, includeOblique: true).Select(item => (
            ElementIdHelper.GetRaw(item.Host.Id),
            item.Frame,
            item.Host.IsWall && item.Host.WallAxes.Any(axis =>
                LineDimensionWitness.ClassifyHostDirection(dimensionDirection, axis.End - axis.Start) == WitnessHost.Crossing)))];

    /// <summary>Footprints for measuring free depth, with wall centreline segments across openings at the cut elevation.</summary>
    internal List<(long HostId, LabelQuad Frame)> CollectDepthFrames(XYZ dimensionDirection)
        => [.. EnumerateFootprints(dimensionDirection, includeOpeningAxes: true).Select(static item => (ElementIdHelper.GetRaw(item.Host.Id), item.Frame))];

    private IEnumerable<(Host Host, LabelQuad Frame)> EnumerateFootprints(
        XYZ dimensionDirection, bool includeOpeningAxes = false, bool includeOblique = false)
    {
        for (int i = 0; i < Hosts.Count; i++)
        {
            Host host = Hosts[i];
            if (!includeOblique && host.IsWall && !CanReferenceWall(host, dimensionDirection))
            {
                continue;
            }

            HostFootprints footprints = _footprints[i] ??= GetHostFootprints(i);
            foreach (LabelQuad frame in footprints.Solid)
            {
                yield return (host, frame);
            }

            if (includeOpeningAxes)
            {
                foreach (LabelQuad axis in footprints.OpeningAxes)
                {
                    yield return (host, axis);
                }
            }
        }
    }

    private HostFootprints GetHostFootprints(int index)
    {
        Host host = Hosts[index];
        if (host.IsWall && host.LocationCurve is Line line)
        {
            HostFootprints? section = GetSectionFrames(index, line);
            if (section is not null)
            {
                return section;
            }
        }

        return new([CreateHostFootprint(host, _view)], []);
    }

    private HostFootprints? GetSectionFrames(int index, Line line)
    {
        Host host = Hosts[index];
        if (CutElevation < host.ViewBox.Min.Z || CutElevation > host.ViewBox.Max.Z)
        {
            return null;
        }

        if (_view.Document.GetElement(host.Id) is Wall wall)
        {
            HostFootprints? wallSection = TryGetWallSectionFrames(wall, line);
            if (wallSection is not null)
            {
                return wallSection;
            }
        }

        LabelQuad[] solidSection = BuildSolidSectionFrames(index, line);
        return solidSection.Length > 0 ? new(solidSection, []) : null;
    }

    private HostFootprints? TryGetWallSectionFrames(Wall wall, Line line)
    {
        if (!wall.IsValidObject || wall.IsStackedWall || BoundaryWeightResolver.IsCurtain(wall))
        {
            return null;
        }

        double width;
        try
        {
            width = wall.Width;
        }
        catch (Exception ex) when (IsDeadGeometry(ex))
        {
            return null;
        }

        if (width <= 1e-9)
        {
            return null;
        }

        if (!TryPlanBasis(line.Direction, out XYZ axis, out XYZ up))
        {
            return null;
        }

        double from = Math.Min(line.GetEndPoint(0).DotProduct(axis), line.GetEndPoint(1).DotProduct(axis));
        double to = Math.Max(line.GetEndPoint(0).DotProduct(axis), line.GetEndPoint(1).DotProduct(axis));
        if (to - from <= 1e-9)
        {
            return null;
        }

        double across = (line.GetEndPoint(0).DotProduct(up) + line.GetEndPoint(1).DotProduct(up)) / 2;
        double halfWidth = width / 2;
        var planAxis = new LabelPoint(axis.X, axis.Y);
        var spans = new List<(double A, double B)> { (from, to) };
        try
        {
            foreach (ElementId insertId in wall.FindInserts(addRectOpenings: true, includeShadows: false, includeEmbeddedWalls: false, includeSharedEmbeddedInserts: false))
            {
                Element? insert = _view.Document.GetElement(insertId);
                BoundingBoxXYZ? box = insert?.get_BoundingBox(_view);
                if (box is null || box.Max.Z < CutElevation || box.Min.Z > CutElevation)
                {
                    continue;
                }

                var opening = new XyBox(box.Min.X, box.Min.Y, box.Max.X, box.Max.Y);
                spans = LabelWallSection.SubtractOpening(spans, opening, planAxis, SectionGapFt);
                if (spans.Count == 0)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (IsDeadGeometry(ex))
        {
            spans = [(from, to)];
        }

        var result = new List<LabelQuad>(spans.Count);
        foreach ((double A, double B) in spans)
        {
            if (B - A <= 1e-6)
            {
                continue;
            }

            XYZ center = (axis * ((A + B) / 2)) + (up * across);
            result.Add(new LabelQuad(new LabelPoint(center.X, center.Y), planAxis, (B - A) / 2, halfWidth));
        }

        return new([.. result], LabelWallSection.OpeningAxes(from, to, spans, planAxis, across));
    }

    private LabelQuad[] BuildSolidSectionFrames(int index, Line line)
    {
        if (!TryPlanBasis(line.Direction, out XYZ axis, out XYZ up))
        {
            return [];
        }
        var spans = new List<(double A, double B)>();
        double minUp = double.PositiveInfinity;
        double maxUp = double.NegativeInfinity;
        foreach (Solid solid in GetHostSolids(index))
        {
            FaceArray faces;
            try
            {
                faces = solid.Faces;
            }
            catch (Exception ex) when (IsDeadGeometry(ex))
            {
                continue;
            }

            foreach (Face face in faces)
            {
                if (face is not PlanarFace { FaceNormal: { } normal }
                    || Math.Abs(normal.Z) > 1e-6
                    || Math.Abs(normal.DotProduct(axis)) > 1e-3)
                {
                    continue;
                }

                try
                {
                    using Mesh mesh = face.Triangulate();
                    for (int t = 0; t < mesh.NumTriangles; t++)
                    {
                        MeshTriangle triangle = mesh.get_Triangle(t);
                        double minAlong = double.PositiveInfinity;
                        double maxAlong = double.NegativeInfinity;
                        for (int i = 0; i < 3; i++)
                        {
                            XYZ p = triangle.get_Vertex(i);
                            XYZ q = triangle.get_Vertex((i + 1) % 3);
                            double dp = p.Z - CutElevation;
                            double dq = q.Z - CutElevation;
                            if (dp * dq > 0 || dp == dq)
                            {
                                continue;
                            }

                            XYZ hit = p + ((q - p) * (dp / (dp - dq)));
                            double along = hit.DotProduct(axis);
                            minAlong = Math.Min(minAlong, along);
                            maxAlong = Math.Max(maxAlong, along);
                            double across = hit.DotProduct(up);
                            minUp = Math.Min(minUp, across);
                            maxUp = Math.Max(maxUp, across);
                        }

                        if (maxAlong - minAlong > 1e-6)
                        {
                            spans.Add((minAlong, maxAlong));
                        }
                    }
                }
                catch (Exception ex) when (IsDeadGeometry(ex))
                {
                    continue;
                }
            }
        }

        spans.Sort();
        var quads = new List<LabelQuad>();
        for (int i = 0; i < spans.Count;)
        {
            (double from, double to) = spans[i++];
            while (i < spans.Count && spans[i].A <= to + SectionGapFt)
            {
                to = Math.Max(to, spans[i++].B);
            }

            XYZ center = (axis * ((from + to) / 2)) + (up * ((minUp + maxUp) / 2));
            quads.Add(new LabelQuad(new LabelPoint(center.X, center.Y), new LabelPoint(axis.X, axis.Y), (to - from) / 2, (maxUp - minUp) / 2));
        }

        return [.. quads];
    }

    private static LabelQuad CreateHostFootprint(Host host, View view)
    {
        Outline section = host.Section;
        LabelQuad bounds = LabelQuad.FromBox(new XyBox(section.MinimumPoint.X, section.MinimumPoint.Y, section.MaximumPoint.X, section.MaximumPoint.Y));
        Element element = view.Document.GetElement(host.Id);
        XYZ? direction = element switch
        {
            Wall => (host.LocationCurve as Line)?.Direction,
            FamilyInstance column when host.LocationCurve is null => column.GetTransform().BasisX,
            _ => null,
        };
        if (direction is null || Math.Abs(direction.X) < 1e-9 || Math.Abs(direction.Y) < 1e-9)
        {
            return bounds;
        }

        _ = TryPlanBasis(direction, out XYZ axis, out XYZ up);
        double minAlong = double.PositiveInfinity;
        double maxAlong = double.NegativeInfinity;
        double minUp = double.PositiveInfinity;
        double maxUp = double.NegativeInfinity;
        using Options options = new() { View = view };
        using GeometryElement? geometry = element.get_Geometry(options);
        foreach (XYZ point in EnumerateGeometryPoints(geometry))
        {
            double along = point.DotProduct(axis);
            double across = point.DotProduct(up);
            minAlong = Math.Min(minAlong, along);
            maxAlong = Math.Max(maxAlong, along);
            minUp = Math.Min(minUp, across);
            maxUp = Math.Max(maxUp, across);
        }

        if (minAlong > maxAlong)
        {
            return bounds;
        }

        XYZ center = (axis * ((minAlong + maxAlong) / 2)) + (up * ((minUp + maxUp) / 2));
        return new LabelQuad(new LabelPoint(center.X, center.Y), new LabelPoint(axis.X, axis.Y), (maxAlong - minAlong) / 2, (maxUp - minUp) / 2);
    }

    private static IEnumerable<XYZ> EnumerateGeometryPoints(GeometryElement? geometry)
    {
        if (geometry is null)
        {
            yield break;
        }

        foreach (GeometryObject item in geometry)
        {
            IEnumerable<XYZ> points = item switch
            {
                Solid solid => solid.Edges.Cast<Edge>().SelectMany(edge => edge.Tessellate()),
                Curve curve => curve.Tessellate(),
                GeometryInstance instance => EnumerateGeometryPoints(instance.GetInstanceGeometry()),
                _ => [],
            };
            foreach (XYZ point in points)
            {
                yield return point;
            }
        }
    }

    private static bool IntersectsRelevantHost(Host host, Outline area, XYZ lineDirection) =>
        host.Section.Intersects(area, 0) && (!host.IsWall || CanReferenceWall(host, lineDirection));

    private static bool IsDeadGeometry(Exception ex)
        => ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException;

    private static bool TryPlanBasis(XYZ direction, out XYZ axis, out XYZ up)    {
        axis = PlanarMath.Flatten(direction);
        if (axis.GetLength() < 1e-9)
        {
            up = axis;
            return false;
        }

        axis = axis.Normalize();
        up = new XYZ(-axis.Y, axis.X, 0);
        return true;
    }

    private static bool CanReferenceWall(Host host, XYZ dimensionDirection)
        => host.WallAxes.Any(axis => LineDimensionWitness.IncludesHost(dimensionDirection, axis.End - axis.Start));

    private static IReadOnlyList<RoomBoundaryWallProbe.WallAxis> CollectColumnAxes(
        FamilyInstance column,
        Curve? locationCurve,
        double shortCurveTolerance,
        double cutElevation)
    {
        IReadOnlyList<RoomBoundaryWallProbe.WallAxis> fromCurve = CollectCurveAxes(locationCurve, shortCurveTolerance, cutElevation);
        if (fromCurve.Count > 0)
        {
            return fromCurve;
        }

        Transform transform = column.GetTransform();
        XYZ origin = new(transform.Origin.X, transform.Origin.Y, cutElevation);
        var axes = new List<RoomBoundaryWallProbe.WallAxis>(2);
        AddPlanAxis(axes, origin, transform.BasisX);
        AddPlanAxis(axes, origin, transform.BasisY);
        return axes;
    }

    private static IReadOnlyList<RoomBoundaryWallProbe.WallAxis> CollectCurveAxes(
        Curve? locationCurve,
        double shortCurveTolerance,
        double cutElevation)
    {
        if (locationCurve is null)
        {
            return [];
        }

        return [.. CurveHelper.TessellateSegments(locationCurve, minSegmentLength: 0)
            .Where(segment => PlanarMath.DistanceXy(segment.Start, segment.End) >= shortCurveTolerance)
            .Select(segment => new RoomBoundaryWallProbe.WallAxis(
                new XYZ(segment.Start.X, segment.Start.Y, cutElevation),
                new XYZ(segment.End.X, segment.End.Y, cutElevation)))];
    }

    private static void AddPlanAxis(
        List<RoomBoundaryWallProbe.WallAxis> axes,
        XYZ origin,
        XYZ basis)
    {
        XYZ direction = PlanarMath.Flatten(basis);
        if (direction.GetLength() <= 1e-9)
        {
            return;
        }

        XYZ end = origin + direction.Normalize();
        axes.Add(new RoomBoundaryWallProbe.WallAxis(origin, end));
    }
}

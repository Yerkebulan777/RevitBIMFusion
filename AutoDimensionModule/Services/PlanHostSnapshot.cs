using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Видимые стены и колонны вида: Id и препятствия текста. Стена ещё параллельна или перпендикулярна линии.
internal sealed class PlanHostSnapshot : IDisposable
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    private const double HostCellFt = 10;

    internal readonly record struct Host(
        ElementId Id,
        BoundingBoxXYZ ViewBox,
        Outline Section,
        IReadOnlyList<RoomBoundaryWallProbe.WallAxis> WallAxes,
        Curve? LocationCurve,
        XYZ? LocationPoint,
        bool IsWall);

    private readonly PlanXyIndex _index;
    private readonly View _view;
    private readonly LabelQuad[]?[] _footprints;
    // Тела хоста — по требованию; их геометрия живёт в _owned, пока жив снимок (Dispose).
    private readonly Solid[]?[] _solids;
    private readonly List<GeometryElement> _owned = [];
    // Коллизии по концам отрезка на плоскости сечения: один и тот же отрезок в разных проходах склейки.
    private readonly Dictionary<(long, long, long, long), int> _collisions = [];

    private PlanHostSnapshot(IReadOnlyList<Host> hosts, double cutElevation, PlanXyIndex index, View view)
    {
        Hosts = hosts;
        CutElevation = cutElevation;
        _index = index;
        _view = view;
        _footprints = new LabelQuad[hosts.Count][];
        _solids = new Solid[hosts.Count][];
    }

    internal IReadOnlyList<Host> Hosts { get; }

    internal double CutElevation { get; }

    public void Dispose()
    {
        foreach (GeometryElement geometry in _owned)
        {
            geometry.Dispose();
        }
    }

    internal static PlanHostSnapshot Collect(ViewPlan view, double cutElevation)
    {
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var hosts = new List<Host>();
        foreach (Element element in ViewHelper.CollectInView(view, HostCategories))
        {
            BoundingBoxXYZ? viewBox = element.get_BoundingBox(view);
            if (viewBox is null)
            {
                continue;
            }

            Curve? locationCurve = (element.Location as LocationCurve)?.Curve;
            bool isWall = element is Wall;
            IReadOnlyList<RoomBoundaryWallProbe.WallAxis> axes = element switch
            {
                Wall => CollectCurveAxes(locationCurve, shortCurveTolerance, cutElevation),
                FamilyInstance column => CollectColumnAxes(column, locationCurve, shortCurveTolerance, cutElevation),
                _ => [],
            };
            Outline section = PlanOutline.FromXy(viewBox.Min.X, viewBox.Min.Y, viewBox.Max.X, viewBox.Max.Y, cutElevation);
            hosts.Add(new Host(
                element.Id,
                viewBox,
                section,
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall));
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

        return new PlanHostSnapshot(hosts, cutElevation, index, view);
    }

    // Id: пересечение Outline-полосы 150 мм во все стороны. Колонна — только Outline;
    // стена ещё параллельна или перпендикулярна линии. SortedSet. Периметр (до offset) и Id размеров.
    internal IReadOnlyList<long> CollectOutlineIds(RoomLineCornerJoin.AxisSpan line, double pad)
    {
        if (pad <= 1e-9)
        {
            return [];
        }

        Outline area = PlanOutline.FromLine(
            RoomLineCornerJoin.PointAt(line, line.AlongMin, CutElevation),
            RoomLineCornerJoin.PointAt(line, line.AlongMax, CutElevation),
            pad,
            pad,
            CutElevation);
        var ids = new SortedSet<long>();
        VisitIntersecting(area, host =>
        {
            if (host.Id != ElementId.InvalidElementId && Hits(host, area, line.Direction))
            {
                _ = ids.Add(ElementIdHelper.GetRaw(host.Id));
            }

            return true;
        });

        return [.. ids];
    }

    // Коллизии линии: стены и колонны, в телах которых отрезок на плоскости сечения лежит дольше CornerJoinMm. Касание торцом — нет.
    // Тело режется по своей геометрии (IntersectWithCurve): проёмы, криволинейные стены и наклонные колонны учтены.
    internal int CollisionCount(XYZ start, XYZ end)
    {
        double minOverlap = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        XYZ flatStart = new(start.X, start.Y, CutElevation);
        XYZ flatEnd = new(end.X, end.Y, CutElevation);
        if (flatStart.DistanceTo(flatEnd) <= minOverlap)
        {
            return 0;
        }

        // Концы на плоскости сечения: по XY ключ однозначен.
        var key = (Key(flatStart.X), Key(flatStart.Y), Key(flatEnd.X), Key(flatEnd.Y));
        if (_collisions.TryGetValue(key, out int known))
        {
            return known;
        }

        int count = 0;
        using Line segment = Line.CreateBound(flatStart, flatEnd);
        using var options = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
        _index.Visit(XyBox.FromUnordered(flatStart.X, flatStart.Y, flatEnd.X, flatEnd.Y), index =>
        {
            if (Crosses(index, segment, options, minOverlap))
            {
                count++;
            }
        });

        _collisions.Add(key, count);
        return count;
    }

    // Миллионные футов: ключ памяти без ошибки округления.
    private static long Key(double feet) => (long)Math.Round(feet * 1e6);

    // Отрезок внутри тел хоста дольше minOverlap. Тела — по очереди; как только набралось, дальше не считаем.
    private bool Crosses(int index, Line segment, SolidCurveIntersectionOptions options, double minOverlap)
    {
        double length = 0;
        foreach (Solid solid in SolidsOf(index))
        {
            using SolidCurveIntersection hits = solid.IntersectWithCurve(segment, options);
            for (int i = 0; i < hits.SegmentCount; i++)
            {
                using Curve part = hits.GetCurveSegment(i);
                length += part.Length;
            }

            if (length > minOverlap)
            {
                return true;
            }
        }

        return false;
    }

    // Тела хоста: геометрия элемента, экземпляр семейства — через GetInstanceGeometry. Кэш на снимок.
    private Solid[] SolidsOf(int index) => _solids[index] ??= LoadSolids(index);

    private Solid[] LoadSolids(int index)
    {
        var solids = new List<Solid>();
        using var options = new Options();
        GeometryElement? geometry = _view.Document.GetElement(Hosts[index].Id).get_Geometry(options);
        if (geometry is not null)
        {
            _owned.Add(geometry);
            CollectSolids(geometry, solids);
        }

        return [.. solids];
    }

    private void CollectSolids(GeometryElement geometry, List<Solid> solids)
    {
        foreach (GeometryObject item in geometry)
        {
            switch (item)
            {
                case Solid solid when solid.Volume > 0:
                    solids.Add(solid);
                    break;
                case GeometryInstance instance:
                    GeometryElement inner = instance.GetInstanceGeometry();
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

    internal List<LabelQuad> CollectObstacles(XYZ dimensionDirection)
    {
        var quads = new List<LabelQuad>();
        for (int i = 0; i < Hosts.Count; i++)
        {
            Host host = Hosts[i];
            if (host.IsWall && !Participates(host, dimensionDirection))
            {
                continue;
            }

            // Рамки по геометрии вида — один раз на хост, только для препятствий раскладки.
            _footprints[i] ??= Footprints(i);
            quads.AddRange(_footprints[i]!);
        }

        return quads;
    }

    // Стена: рамка на каждый непрерывный участок сечения на CutZ — проём в сечении не препятствие.
    // Не режется плоскостью (ниже/выше CutZ) или не прямая — одна рамка по виду.
    private LabelQuad[] Footprints(int index)
    {
        Host host = Hosts[index];
        if (host.IsWall && host.LocationCurve is Line line)
        {
            LabelQuad[] section = SectionQuads(index, line);
            if (section.Length > 0)
            {
                return section;
            }
        }

        return [Footprint(host, _view)];
    }

    // Боковые грани (нормаль ⟂ оси стены) триангулируются и режутся плоскостью CutZ: отрезки на оси — интервалы
    // стены на CutZ. Без булевых операций; проём — разрыв между интервалами. Поперёк — габарит боковых граней.
    private LabelQuad[] SectionQuads(int index, Line line)
    {
        const double gap = 0.005;
        XYZ planar = new(line.Direction.X, line.Direction.Y, 0);
        if (planar.GetLength() < 1e-9)
        {
            return [];
        }

        XYZ axis = planar.Normalize();
        XYZ up = new(-axis.Y, axis.X, 0);
        var spans = new List<(double A, double B)>();
        double minUp = double.PositiveInfinity;
        double maxUp = double.NegativeInfinity;
        foreach (Solid solid in SolidsOf(index))
        {
            foreach (Face face in solid.Faces)
            {
                if (face is not PlanarFace { FaceNormal: { } normal }
                    || Math.Abs(normal.Z) > 1e-6
                    || Math.Abs(normal.DotProduct(axis)) > 1e-3)
                {
                    continue;
                }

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
        }

        spans.Sort();
        var quads = new List<LabelQuad>();
        for (int i = 0; i < spans.Count;)
        {
            (double from, double to) = spans[i++];
            while (i < spans.Count && spans[i].A <= to + gap)
            {
                to = Math.Max(to, spans[i++].B);
            }

            XYZ center = (axis * ((from + to) / 2)) + (up * ((minUp + maxUp) / 2));
            quads.Add(new LabelQuad(new LabelPoint(center.X, center.Y), new LabelPoint(axis.X, axis.Y), (to - from) / 2, (maxUp - minUp) / 2));
        }

        return [.. quads];
    }

    // Осевые — AABB сечения. Повёрнутые — рамка по своей оси: AABB диагонали занял бы угол плана.
    private static LabelQuad Footprint(Host host, View view)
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

        XYZ axis = new XYZ(direction.X, direction.Y, 0).Normalize();
        XYZ up = new(-axis.Y, axis.X, 0);
        double minAlong = double.PositiveInfinity;
        double maxAlong = double.NegativeInfinity;
        double minUp = double.PositiveInfinity;
        double maxUp = double.NegativeInfinity;
        using Options options = new() { View = view };
        using GeometryElement? geometry = element.get_Geometry(options);
        foreach (XYZ point in Points(geometry))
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

    private static IEnumerable<XYZ> Points(GeometryElement? geometry)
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
                GeometryInstance instance => Points(instance.GetInstanceGeometry()),
                _ => [],
            };
            foreach (XYZ point in points)
            {
                yield return point;
            }
        }
    }

    private static bool Hits(Host host, Outline area, XYZ lineDirection) =>
        host.Section.Intersects(area, 0) && (!host.IsWall || Participates(host, lineDirection));

    private static bool Participates(Host host, XYZ dimensionDirection)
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

        return [.. CurveHelper.TessellateSegments(locationCurve, shortCurveTolerance)
            .Select(segment => new RoomBoundaryWallProbe.WallAxis(
                new XYZ(segment.Start.X, segment.Start.Y, cutElevation),
                new XYZ(segment.End.X, segment.End.Y, cutElevation)))];
    }

    private static void AddPlanAxis(
        List<RoomBoundaryWallProbe.WallAxis> axes,
        XYZ origin,
        XYZ basis)
    {
        XYZ direction = new(basis.X, basis.Y, 0);
        if (direction.GetLength() <= 1e-9)
        {
            return;
        }

        XYZ end = origin + direction.Normalize();
        axes.Add(new RoomBoundaryWallProbe.WallAxis(origin, end));
    }
}

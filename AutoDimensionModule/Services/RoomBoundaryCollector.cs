using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCollector
{
    // Буферы, кэш и контекст одного прогона CollectBoundaryLines — общие для всех комнат уровня.
    private sealed class CollectState(ViewPlan view, RoomBoundaryElementProbe.Probe probe, double cutElevation)
    {
        public readonly ViewPlan View = view;
        public readonly RoomBoundaryElementProbe.Probe Probe = probe;
        public readonly double CutElevation = cutElevation;

        public readonly List<RoomBoundarySegment> Segments = new(100);
        public readonly List<RoomLine> LocalMerged = new(100);
    }

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        if (view.GenLevel is null)
        {
            return [];
        }

        var rooms = new List<Room>();
        using FilteredElementCollector collector = view.Document.CollectElements();
        foreach (Room room in collector
            .OfClass(typeof(SpatialElement))
            .WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id))
            .OfType<Room>())
        {
            if (room is { Location: LocationPoint, Perimeter: > 5 })
            {
                rooms.Add(room);
            }
        }

        // Большие первыми (изопериметрическая площадь): их границы — опорные до фильтра малых.
        rooms.Sort(static (left, right) =>
            RoomIsoperimetricArea.From(right.Area, right.Perimeter)
                .CompareTo(RoomIsoperimetricArea.From(left.Area, left.Perimeter)));
        return rooms;
    }


    // Стадия 02 (Finish → локальный merge). Выход — только локально смерженные линии:
    // finish-снимок отдельно не нужен. Offset + дотяг/отсев (03) и шаги 6–7 — в RoomBoundaryPipeline.
    public static List<RoomLine> CollectBoundaryLines(IEnumerable<Room> rooms, ViewPlan view, PlanHostSnapshot hosts)
    {
        using SpatialElementBoundaryOptions boundaryOptions = new()
        {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
            StoreFreeBoundaryFaces = true,
        };
        var state = new CollectState(view, new RoomBoundaryElementProbe.Probe(hosts), hosts.CutElevation);

        foreach (Room room in rooms)
        {
            CollectOneRoom(state, room, boundaryOptions);
        }

        return state.LocalMerged;
    }

    private static void CollectOneRoom(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
        state.Segments.Clear();
        ProcessRoom(state, room, boundaryOptions);

        List<RoomLine> roomFinish = RoomOffsetLineBuilder.Build(state.Segments, room, state.CutElevation);
        List<RoomLine> bridged = RoomFinishGapCloser.Close(roomFinish);

        // Жадный merge внутри комнаты, только коллинеарная склейка (перпендикулярные углы
        // не дотягиваются). Чисто Invisible остаются и снимаются на стадии 07 (`Invisible always`)
        // — после геометрического фильтра.
        List<RoomLine> merged = RoomLineMerger.MergeInsideRoom(bridged);
        state.LocalMerged.AddRange(merged);
    }

    // Обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон (площадь → внешний = max |area|); RegisterRoomPolygon;
    // (2) квадрат 150×150 мм на секущей плана (View Range Cut Plane), центр = середина
    // → видимый элемент OST_Walls / OST_StructuralColumns (кэш прогона, шаг 2.5). Без ElementId
    // и длина ≤ BoundaryNoIdSkipMaxMm — сегмент не создаётся; длиннее → вес Invisible → отсев на стадии 07.
    private static void ProcessRoom(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
        var roomRef = new RoomRef(
            room.Id,
            RoomIsoperimetricArea.From(room.Area, room.Perimeter),
            room.UniqueId,
            room.Number ?? "");

        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        var loopBuffers = new List<(List<(IList<XYZ> Points, XYZ Midpoint, double LengthMm)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();
            var curves = new List<(IList<XYZ> Points, XYZ Midpoint, double LengthMm)>();

            foreach (Curve curve in CloseIfcLoop(curveLoop, state.CutElevation))
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                if (lengthMm >= DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    XYZ midpoint = curve.Evaluate(0.5, true);
                    curves.Add((points, midpoint, lengthMm));
                }
            }

            double absArea = AbsPolygonArea(polygon);
            loopBuffers.Add((curves, polygon, absArea));
        }

        int outerIndex = 0;
        double bestArea = -1.0;

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            if (loopBuffers[idx].AbsArea > bestArea)
            {
                bestArea = loopBuffers[idx].AbsArea;
                outerIndex = idx;
            }
        }

        // Полигон регистрируется до привязки 2.5: winding задаёт внутреннюю нормаль finish-линий.
        var polygonLoops = new List<List<XYZ>>(loopBuffers.Count);

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            List<XYZ> polygon = loopBuffers[idx].Polygon;

            if (polygon.Count >= 3)
            {
                polygonLoops.Add(polygon);
            }
        }

        if (polygonLoops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            (List<(IList<XYZ> Points, XYZ Midpoint, double LengthMm)> curves, _, _) = loopBuffers[idx];

            bool isHole = idx != outerIndex;

            for (int curveIndex = 0; curveIndex < curves.Count; curveIndex++)
            {
                (IList<XYZ> points, XYZ midpoint, double lengthMm) = curves[curveIndex];
                ElementId resolvedId = lengthMm >= DimensionThresholds.BoundaryIdPlanProbeMinSegmentLengthMm
                    ? state.Probe.Resolve(midpoint, points)
                    : ElementId.InvalidElementId;

                if (resolvedId == ElementId.InvalidElementId)
                {
                    if (lengthMm <= DimensionThresholds.BoundaryNoIdSkipMaxMm)
                    {
                        continue;
                    }
                }

                BoundaryWeight weight = ResolveWeight(state, resolvedId, isHole);

                // Контур 02 DIM Finish показывает грань как есть — отсева по видимости на шаге 2 нет.
                AddSegments(roomRef, resolvedId, weight, points, state.Segments);
            }
        }
    }

    // Дыра: разделитель → Invisible (иначе стал бы RoomHole); видим → RoomHole, иначе Invisible.
    private static BoundaryWeight ResolveWeight(CollectState state, ElementId elementId, bool isHole)
    {
        Element? element = state.View.Document.GetElement(elementId);

        return !isHole
            ? BoundaryWeightResolver.Resolve(element, state.View)
            : element?.Category?.Id == _roomSeparationCategoryId
            || element is null
            || !state.View.IsElementVisibleInView(element)
            ? BoundaryWeight.Invisible
            : BoundaryWeight.RoomHole;
    }

    private static double AbsPolygonArea(List<XYZ> polygon) =>
        polygon.Count < 3
            ? 0
            : Math.Abs(PlanarMath.SignedArea(polygon));


    // Точки петли для полигона комнаты: последняя точка кривой — первая точка следующей, дубли стыка
    // схлопываются (та же нормализация, что в GeometryHelper.TessellateBoundaryLoop).
    private static void AppendPolygonPoints(IList<XYZ> points, List<XYZ> polygon)
    {
        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            if (polygon.Count == 0 || !polygon[^1].IsAlmostEqualTo(points[idx]))
            {
                polygon.Add(points[idx]);
            }
        }
    }


    // Тесселированная кривая контура → линейные сегменты.
    private static void AddSegments(RoomRef room, ElementId elementId, BoundaryWeight weight, IList<XYZ> points, List<RoomBoundarySegment> segments)
    {
        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            XYZ start = points[idx];
            XYZ end = points[idx + 1];

            if (start.IsAlmostEqualTo(end))
            {
                continue;
            }

            segments.Add(new RoomBoundarySegment(
                room,
                elementId,
                weight,
                Line.CreateBound(start, end)));
        }
    }

    private const double IfcLoopIntersectionEpsilon = 1e-7;
    private static readonly double _ifcConnectedFt = UnitManager.MmToFoot(0.5);
    private static readonly double _ifcGapLimitFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopGapMm);
    private static readonly double _ifcCollinearPerpFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopCollinearPerpMm);
    private static readonly double _ifcParallelSin = SegmentMergePredicate.AlmostEqualTolerance;

    private static List<Curve> CloseIfcLoop(CurveLoop loop, double cutZ)
    {
        var source = new List<Curve>();
        foreach (Curve curve in loop)
        {
            source.Add(curve);
        }

        if (source.Count == 0)
        {
            return source;
        }

        var segments = new List<PlanarSegment>(source.Count);

        foreach (Curve curve in source)
        {
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ cutStart = new(start.X, start.Y, cutZ);
            XYZ cutEnd = new(end.X, end.Y, cutZ);
            segments.Add(new PlanarSegment(cutStart, cutEnd));
        }

        LoopGapCloseResult closed = LoopGapCloser.Close(segments, _ifcGapLimitFt, _ifcConnectedFt, _ifcParallelSin, _ifcCollinearPerpFt, IfcLoopIntersectionEpsilon);

        if (closed.Inserted == 0 && closed.Corners == 0 && closed.Collinear == 0)
        {
            return source;
        }

        var result = new List<Curve>(closed.Segments.Count);

        foreach (PlanarSegment segment in closed.Segments)
        {
            var bound = Line.CreateBound(segment.Start, segment.End);
            result.Add(bound);
        }

        return result;
    }
}

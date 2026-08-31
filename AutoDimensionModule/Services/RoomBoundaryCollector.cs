using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCollector
{
    // Буферы, кэш и контекст одного прогона CollectBoundaryLines — общие для всех комнат уровня.
    private sealed class CollectState(ViewPlan view, RoomBoundaryElementProbe.Probe probe, DimLog log, double cutElevation)
    {
        public readonly ViewPlan View = view;
        public readonly RoomBoundaryElementProbe.Probe Probe = probe;
        public readonly DimLog Log = log;
        public readonly double CutElevation = cutElevation;

        public readonly List<RoomBoundarySegment> Segments = new(100);
        public readonly List<RoomLine> LocalMerged = new(100);
        public readonly Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> InvisibleHints = new();
    }

    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        Document doc = view.Document;
        var rooms = new List<Room>();

        if (view.GenLevel is not null)
        {
            FilteredElementCollector collector = new FilteredElementCollector(doc)
                .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter())
                .WherePasses(new ElementLevelFilter(view.GenLevel.Id));

            foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
            {
                if (spatialElement is Room { Location: LocationPoint, Perimeter: > 5 } room)
                {
                    rooms.Add(room);
                }
            }

            // Большие первыми: их границы — опорные до фильтра малых.
            rooms.Sort(static (left, right) => right.Area.CompareTo(left.Area));

            return rooms;
        }

        return rooms;
    }


    // Стадия 02 (Finish → локальный merge). Выход — только локально смерженные линии:
    // finish-снимок отдельно не нужен. Offset + дотяг/отсев (03) и шаги 6–7 — в RoomBoundaryPipeline.
    public static List<RoomLine> CollectBoundaryLines(IEnumerable<Room> rooms, ViewPlan view, PlanHostSnapshot hosts, DimLog log)
    {
        var state = new CollectState(view, new RoomBoundaryElementProbe.Probe(hosts), log, hosts.CutElevation);

        foreach (Room room in rooms)
        {
            CollectOneRoom(state, room);
        }

        return state.LocalMerged;
    }

    private static void CollectOneRoom(CollectState state, Room room)
    {
        state.Segments.Clear();
        state.Log.BeginRoom(room);
        ProcessRoom(state, room);

        List<RoomLine> roomFinish = RoomOffsetLineBuilder.Build(state.Segments, room, state.Log, state.CutElevation);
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
    // и длина ≤ BoundaryNoIdSkipMaxMm — сегмент не создаётся и не логируется; длиннее → вес
    // Invisible → отсев на стадии 07.
    private static void ProcessRoom(CollectState state, Room room)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        LogIfcContour(curveLoops, state.Log);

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

                    state.Log.NoId(lengthMm);
                }
                else
                {
                    state.Log.BoundFound(resolvedId, lengthMm);
                }

                BoundaryWeight weight = ResolveWeight(state, resolvedId, isHole);

                 // Контур 02 DIM Finish показывает грань как есть — отсева по видимости на шаге 2 нет.
                 AddSegments(room, resolvedId, weight, points, state.Segments);
             }
         }
    }

    // Замкнутость IFC-петель комнаты (DBG, сразу): пустой контур или любая открытая петля
    // (внешняя или дыра) — контур разомкнут.
    private static void LogIfcContour(IList<CurveLoop> loops, DimLog log)
    {
        if (loops.Count == 0)
        {
            log.Logger?.LogDebug("IFC empty contour {Room}", log.RoomLabel);
            return;
        }

        foreach (CurveLoop loop in loops)
        {
            if (loop.IsOpen())
            {
                log.Logger?.LogDebug("IFC open loop {Room}", log.RoomLabel);
                return;
            }
        }
    }


    // Дыра: разделитель → Invisible (иначе стал бы RoomHole); видим → RoomHole, иначе Invisible.
    // Причина Invisible копится в DimLog и пишется одной строкой на комнату.
    private static BoundaryWeight ResolveWeight(CollectState state, ElementId elementId, bool isHole)
    {
        Element? element = state.View.Document.GetElement(elementId);

        if (element is null && elementId != ElementId.InvalidElementId)
        {
            state.Log.MissingBoundaryElement(elementId);
        }

        BoundaryWeight weight;
        if (!isHole)
        {
            weight = BoundaryWeightResolver.Resolve(element, state.View, state.Log);
        }
        else if (element?.Category?.Id == _roomSeparationCategoryId
                 || element is null
                 || !state.View.IsElementVisibleInView(element))
        {
            weight = BoundaryWeight.Invisible;
        }
        else
        {
            return BoundaryWeight.RoomHole;
        }

        // Hint-описание (Revit-запросы) и строка invisible-bound — только под Debug:
        // с выключенным Debug горячий цикл не платит за диагностику, которая не будет написана.
        if (weight == BoundaryWeight.Invisible && state.Log.DebugEnabled)
        {
            BoundaryWeightResolver.InvisibleHint hint = DescribeInvisibleCached(state, element, elementId);
            state.Log.InvisibleWeight(elementId, hint.Reason, hint.WidthMm, hint.Group);
        }

        return weight;
    }

    private static BoundaryWeightResolver.InvisibleHint DescribeInvisibleCached(CollectState state, Element? element, ElementId elementId)
    {
        if (state.InvisibleHints.TryGetValue(elementId, out BoundaryWeightResolver.InvisibleHint hint))
        {
            return hint;
        }

        hint = BoundaryWeightResolver.DescribeInvisible(element, elementId, state.View);
        state.InvisibleHints[elementId] = hint;
        return hint;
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
    private static void AddSegments(Room room, ElementId elementId, BoundaryWeight weight, IList<XYZ> points, List<RoomBoundarySegment> segments)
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
                new RoomRef(room.Id, room.Area, room.UniqueId, room.Number ?? ""),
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
            Line bound = Line.CreateBound(segment.Start, segment.End);
            result.Add(bound);
        }

        return result;
    }
}

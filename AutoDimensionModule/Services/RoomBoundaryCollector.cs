using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCollector
{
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


    // Стадия 02 (Finish → локальный merge). Offset + дотяг/отсев (03) и шаги 6–7 — в CollectRoomBoundaries.
    public static (List<RoomLine> Finish, List<RoomLine> LocalMerged) CollectBoundaryLines(
        IEnumerable<Room> rooms, ViewPlan view, DimLog log)
    {
        Solid? probeSphere = RoomBoundarySphereProbe.TryCreateSphere();
        double cutPlaneZ = RoomBoundarySphereProbe.CutPlaneElevation(view);

        var roomSegments = new List<RoomBoundarySegment>(100);
        var finishLines = new List<RoomLine>(100);
        var localMerged = new List<RoomLine>(100);
        var invisibleHints = new Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint>();

        foreach (Room room in rooms)
        {
            CollectOneRoom(room, view, probeSphere, cutPlaneZ, roomSegments, finishLines, localMerged, invisibleHints, log);
        }

        return (finishLines, localMerged);
    }

    private static void CollectOneRoom(
        Room room,
        ViewPlan view,
        Solid? probeSphere,
        double cutPlaneZ,
        List<RoomBoundarySegment> roomSegments,
        List<RoomLine> finishLines,
        List<RoomLine> localMerged,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> invisibleHints,
        DimLog log)
    {
        roomSegments.Clear();
        log.BeginRoom(room);

        IfcKind ifc = ProcessRoom(room, view, probeSphere, cutPlaneZ, roomSegments, invisibleHints, log);

        // Стадия 02 забирает полный контур комнаты, без отсева по видимости. Дотяг коллинеарных
        // разрывов — до локального merge, чтобы мост вошёл в снимок 02. Угол Г не закрывается.
        List<RoomLine> roomFinish = RoomOffsetLineBuilder.Build(roomSegments, log);
        RoomFinishClosure finishClosure = RoomFinishGapCloser.Close(roomFinish);
        finishLines.AddRange(finishClosure.Lines);
        log.FinishClosure(finishClosure.GapBridges);

        // Стадия 02: жадный merge внутри комнаты, только коллинеарная склейка
        // (перпендикулярные углы не дотягиваются). Чисто Invisible остаются
        // на снимке 02 (в малой комнате — без участия в локальном merge)
        // и снимаются на стадии 07 (`Invisible always`) — после геометрического фильтра.
        List<RoomLine> roomLocal = RoomLineMerger.MergeInsideRoom(finishClosure.Lines);
        localMerged.AddRange(roomLocal);

        log.FinishRoom(
            roomSegments.Count,
            roomFinish.Count,
            roomLocal.Count,
            emptyIfc: ifc == IfcKind.Empty,
            openIfc: ifc == IfcKind.Open);
    }

    // Обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон (площадь → внешний = max |area|); RegisterRoomPolygon;
    // (2) шар Ø50 мм на секущей плана (View Range Cut Plane), центр = середина + 50 мм наружу
    // → видимый элемент OST_Walls / OST_StructuralColumns (collector по view.Id). Без ElementId и длина
    // ≤ BoundaryNoIdSkipMaxMm — сегмент не создаётся и не логируется; длиннее → вес
    // Invisible → отсев на стадии 07.
    private enum IfcKind { Closed, Open, Empty }

    private static IfcKind ProcessRoom(
        Room room,
        ViewPlan view,
        Solid? probeSphere,
        double cutPlaneZ,
        List<RoomBoundarySegment> segments,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> invisibleHints,
        DimLog log)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        IfcKind ifc = ClassifyIfc(curveLoops, log);

        var loopBuffers = new List<(List<(IList<XYZ> Points, XYZ Midpoint, double LengthMm)> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();

            var curves = new List<(IList<XYZ> Points, XYZ Midpoint, double LengthMm)>();

            // Стадия 02 рисует ровно эти кривые: всё, что не попало в curves, оставляет в контуре
            // разрыв. Меряем его по цепочке оставленных кривых (последняя замыкается на первую).
            XYZ? firstKeptStart = null;
            XYZ? lastKeptEnd = null;

            (List<Curve> Curves, int Inserted, int Corners, int Collinear) = RoomIfcLoopCloser.Close(curveLoop);
            log.IfcGaps(Inserted, Corners, Collinear);

            foreach (Curve curve in Curves)
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);

                double lengthMm = UnitManager.FootToWholeMm(curve.ApproximateLength);
                XYZ midpoint = curve.Evaluate(0.5, true);

                if (lengthMm < DimensionThresholds.PreMergeMinSegmentLengthMm)
                {
                    log.ShortCulled();
                    continue;
                }

                if (lastKeptEnd is not null)
                {
                    MeasureGap(lastKeptEnd, curve.GetEndPoint(0), log);
                }

                firstKeptStart ??= curve.GetEndPoint(0);
                lastKeptEnd = curve.GetEndPoint(1);

                curves.Add((points, midpoint, lengthMm));
            }

            if (firstKeptStart is not null && lastKeptEnd is not null)
            {
                MeasureGap(lastKeptEnd, firstKeptStart, log);
            }

            loopBuffers.Add((curves, polygon, AbsPolygonArea(polygon)));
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

        // Полигон до шара 2.5: направление «наружу» — тот же winding (внешний CCW, дыры CW ⇒ interior
        // слева), что и внутренняя нормаль finish-линий.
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
                ElementId resolvedId = RoomBoundarySphereProbe.Resolve(
                    view, room, midpoint, points, probeSphere, cutPlaneZ);

                if (resolvedId == ElementId.InvalidElementId)
                {
                    if (lengthMm <= DimensionThresholds.BoundaryNoIdSkipMaxMm)
                    {
                        continue;
                    }

                    log.NoId(lengthMm);
                }
                else
                {
                    log.BoundFound(resolvedId, lengthMm, "sphere");
                }

                BoundaryWeight weight = ResolveWeight(resolvedId, view, isHole, invisibleHints, log);

                // Контур 02 DIM Finish показывает грань как есть — отсева по видимости на шаге 2 нет.
                AddSegments(room, resolvedId, weight, points, segments);
            }
        }

        return ifc;
    }

    // Сводка IsOpen() по IFC-петлям комнаты: любая открытая петля (внешняя или дыра) → разомкнут.
    private static IfcKind ClassifyIfc(IList<CurveLoop> loops, DimLog log)
    {
        if (loops.Count == 0)
        {
            log.IfcEmpty();
            return IfcKind.Empty;
        }

        foreach (CurveLoop loop in loops)
        {
            if (loop.IsOpen())
            {
                log.IfcOpen();
                return IfcKind.Open;
            }
        }

        log.IfcClosed();
        return IfcKind.Closed;
    }


    // Разрыв цепочки finish-кривых (стадия 02): всё, что дальше 1 мм, — дыра в контуре помещения.
    private static void MeasureGap(XYZ from, XYZ to, DimLog log)
    {
        double gapMm = UnitManager.FootToWholeMm(from.DistanceTo(to));

        if (gapMm <= 1.0)
        {
            return;
        }

        log.ContourGap(gapMm);
    }


    // Дыра: разделитель → Invisible (иначе стал бы RoomHole); видим → RoomHole, иначе Invisible.
    // Причина Invisible копится в DimLog и пишется одной строкой на комнату.
    private static BoundaryWeight ResolveWeight(
        ElementId elementId,
        View view,
        bool isHole,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> hints,
        DimLog log)
    {
        Element? element = view.Document.GetElement(elementId);

        if (element is null && elementId != ElementId.InvalidElementId && !hints.ContainsKey(elementId))
        {
            log.MissingBoundaryElement(elementId);
        }

        BoundaryWeight weight;
        if (!isHole)
        {
            weight = BoundaryWeightResolver.Resolve(element, view, log);
        }
        else if (element?.Category?.Id == _roomSeparationCategoryId
                 || element is null
                 || !view.IsElementVisibleInView(element))
        {
            weight = BoundaryWeight.Invisible;
        }
        else
        {
            return BoundaryWeight.RoomHole;
        }

        if (weight == BoundaryWeight.Invisible)
        {
            BoundaryWeightResolver.InvisibleHint hint = DescribeInvisibleCached(element, elementId, view, hints);
            log.InvisibleWeight(elementId, hint.Reason, hint.WidthMm, hint.Group);
        }

        return weight;
    }

    private static BoundaryWeightResolver.InvisibleHint DescribeInvisibleCached(
        Element? element,
        ElementId elementId,
        View view,
        Dictionary<ElementId, BoundaryWeightResolver.InvisibleHint> hints)
    {
        if (hints.TryGetValue(elementId, out BoundaryWeightResolver.InvisibleHint hint))
        {
            return hint;
        }

        hint = BoundaryWeightResolver.DescribeInvisible(element, elementId, view);
        hints[elementId] = hint;
        return hint;
    }


    private static double AbsPolygonArea(List<XYZ> polygon) =>
        polygon.Count < 3
            ? 0
            : Math.Abs(PlanarMath.SignedArea(polygon.ConvertAll(static p => TopologyXyz.ToTopologyPoint(p))));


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

            segments.Add(new RoomBoundarySegment(room, elementId, weight, Line.CreateBound(start, end)));
        }
    }
}

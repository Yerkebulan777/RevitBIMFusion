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
    private sealed class CollectState(
        ViewPlan view,
        RoomBoundaryElementProbe.Probe probe,
        double cutElevation,
        DimStepState[] steps,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        public readonly ViewPlan View = view;
        public readonly RoomBoundaryElementProbe.Probe Probe = probe;
        public readonly double CutElevation = cutElevation;
        public readonly DimStepState[] Steps = steps;
        public readonly IReadOnlyList<RoomHoleGridReach.Axis> WallAxes = wallAxes;
        public readonly RoomHoleGridReach.HoleTargets HoleTargets = holeTargets;

        public readonly List<List<RoomBoundarySegment>> Chords = new(100);
        public readonly List<DimLine> Finish = new(100);
        public readonly Dictionary<DimStep, List<DimLine>> ByStep = [];
        public readonly List<DimLine> Result = new(100);
    }

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        if (view.GenLevel is null)
        {
            return [];
        }

        using FilteredElementCollector collector = view.Document.CollectElements();
        List<Room> rooms = [.. collector
            .OfClass(typeof(SpatialElement))
            .WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id))
            .OfType<Room>()
            .Where(static room => room is { Location: LocationPoint, Perimeter: > 5 })];

        // Большие первыми (изопериметрическая площадь): их границы — опорные до фильтра малых.
        rooms.Sort(static (left, right) =>
            RoomIsoperimetricArea.From(right.Area, right.Perimeter)
                .CompareTo(RoomIsoperimetricArea.From(left.Area, left.Perimeter)));
        return rooms;
    }


    // Finish и каждый включённый шаг комнаты (Отсев, Склейка, Дотяг — в порядке настроек)
    // снимаются отдельно. Отсев и дотяг периметра — один раз, на том же снимке. Наружу — последний шаг.
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) CollectBoundaryLines(
        IEnumerable<Room> rooms,
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimStepState[] steps,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        using SpatialElementBoundaryOptions boundaryOptions = new()
        {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
            StoreFreeBoundaryFaces = true,
        };
        var state = new CollectState(
            view,
            new RoomBoundaryElementProbe.Probe(hosts),
            hosts.CutElevation,
            steps,
            wallAxes,
            holeTargets);
        foreach (DimStepState step in steps)
        {
            state.ByStep[step.Step] = new List<DimLine>(100);
        }

        foreach (Room room in rooms)
        {
            CollectOneRoom(state, room, boundaryOptions);
        }

        List<DimLine> drawnPerimeter = perimeter;
        DimLineJournal.Snap(DimLineStyles.Finish, state.Finish);
        foreach (DimStepState step in steps)
        {
            if (!step.Enabled)
            {
                continue;
            }

            bool drawPerimeter = step.Step is DimStep.Weight or DimStep.Extend;
            if (drawPerimeter)
            {
                drawnPerimeter = ApplyRoom(step.Step, drawnPerimeter, state);
            }

            IReadOnlyList<DimLine> snapped = drawPerimeter
                ? [.. state.ByStep[step.Step], .. drawnPerimeter]
                : state.ByStep[step.Step];
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), snapped);
        }

        return (state.Result, drawnPerimeter);
    }

    // Жадный merge: только коллинеарная склейка, перпендикулярные углы не дотягиваются.
    private static List<DimLine> ApplyRoom(DimStep step, List<DimLine> lines, CollectState state)
        => step switch
        {
            DimStep.Weight => RoomBoundaryFilter.DropShort(lines),
            DimStep.RoomMerge => RoomLineMerger.MergeInsideRoom(lines),
            DimStep.Extend => [.. RoomLineWallExtender.Extend(lines, state.WallAxes, state.HoleTargets)
                .Select(line => line.WithBoundaryWeight(state.View))],
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы комнаты."),
        };

    private static void CollectOneRoom(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
        state.Chords.Clear();
        ProcessRoom(state, room, boundaryOptions);

        List<DimLine> lines = RoomOffsetLineBuilder.Build(state.Chords, room, state.CutElevation);
        state.Finish.AddRange(lines);
        foreach (DimStepState step in state.Steps)
        {
            if (!step.Enabled)
            {
                continue;
            }

            lines = ApplyRoom(step.Step, lines, state);

            state.ByStep[step.Step].AddRange(lines);
        }

        state.Result.AddRange(lines);
    }

    // Обход IFC-петель: (0) закрытие разрывов (вставка / угол / середина) до ElementId;
    // (1) тесселляция + полигон (площадь → внешний = max |area|); RegisterRoomPolygon;
    // (2) хорда длиннее FinishProbeStepMm делится на равные части. Квадрат 150×150 мм
    // на секущей — в середине каждой части. Вес линии — лучший среди частей.
    // Без ElementId → Invisible. Короткие хорды доходят до отсева: он снимает их до склейки.
    private static void ProcessRoom(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
        var roomRef = new RoomRef(
            room.Id,
            RoomIsoperimetricArea.From(room.Area, room.Perimeter));

        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        var loopBuffers = new List<(List<IList<XYZ>> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();
            var curves = new List<IList<XYZ>>();

            foreach (Curve curve in CloseIfcLoop(curveLoop, state.CutElevation))
            {
                IList<XYZ> points = curve.Tessellate();
                AppendPolygonPoints(points, polygon);
                curves.Add(points);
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

        // Полигон регистрируется до привязки ElementId: winding задаёт внутреннюю нормаль finish-линий.
        List<List<XYZ>> polygonLoops = [.. loopBuffers.Select(static loop => loop.Polygon).Where(static polygon => polygon.Count >= 3)];

        if (polygonLoops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        double minChord = state.View.Document.Application.ShortCurveTolerance;

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            List<IList<XYZ>> curves = loopBuffers[idx].Curves;

            bool isHole = idx != outerIndex;

            foreach (IList<XYZ> points in curves)
            {
                for (int pointIndex = 0; pointIndex < points.Count - 1; pointIndex++)
                {
                    List<RoomBoundarySegment> pieces = ProbeChord(
                        state, roomRef, points[pointIndex], points[pointIndex + 1], isHole, minChord);
                    if (pieces.Count > 0)
                    {
                        state.Chords.Add(pieces);
                    }
                }
            }
        }
    }

    // Одна хорда — одна линия. Части несут свои ElementId; вес линии берёт лучший.
    private static List<RoomBoundarySegment> ProbeChord(
        CollectState state,
        RoomRef room,
        XYZ start,
        XYZ end,
        bool isHole,
        double minChord)
    {
        double lengthFt = start.DistanceTo(end);
        if (lengthFt < minChord)
        {
            return [];
        }

        var pieces = new List<RoomBoundarySegment>();
        foreach ((XYZ pieceStart, XYZ pieceEnd, ElementId resolvedId) in state.Probe.Pieces(start, end))
        {
            (BoundaryWeight weight, string why) = ResolveWeight(state, resolvedId, isHole);
            pieces.Add(new RoomBoundarySegment(room, resolvedId, weight, Line.CreateBound(pieceStart, pieceEnd), why));
        }

        return pieces;
    }

    // Дыра: разделитель → Invisible (иначе стал бы RoomHole); видим → RoomHole, иначе Invisible.
    private static (BoundaryWeight Weight, string Why) ResolveWeight(CollectState state, ElementId elementId, bool isHole)
    {
        Element? element = state.View.Document.GetElement(elementId);

        if (!isHole)
        {
            return BoundaryWeightResolver.ResolveWithWhy(element, state.View);
        }

        if (element?.Category?.Id == _roomSeparationCategoryId || element is null || !state.View.IsElementVisibleInView(element))
        {
            return (BoundaryWeight.Invisible, "проём скрыт/разделитель");
        }

        return (BoundaryWeight.RoomHole, "видимый проём");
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


    private const double IfcLoopIntersectionEpsilon = 1e-7;
    private static readonly double _ifcConnectedFt = UnitManager.MmToFoot(0.5);
    private static double IfcGapLimitFt => UnitManager.MmToFoot(DimensionThresholds.IfcLoopGapMm);
    private static double IfcCollinearPerpFt => UnitManager.MmToFoot(DimensionThresholds.IfcLoopCollinearPerpMm);
    private static readonly double _ifcParallelSin = SegmentMergePredicate.AlmostEqualTolerance;

    private static List<Curve> CloseIfcLoop(CurveLoop loop, double cutZ)
    {
        List<Curve> source = [.. loop];
        if (source.Count == 0)
        {
            return source;
        }

        List<PlanarSegment> segments = [.. source.Select(curve => new PlanarSegment(AtCut(curve.GetEndPoint(0)), AtCut(curve.GetEndPoint(1))))];

        LoopGapCloseResult closed = LoopGapCloser.Close(segments, IfcGapLimitFt, _ifcConnectedFt, _ifcParallelSin, IfcCollinearPerpFt, IfcLoopIntersectionEpsilon);

        if (closed.Inserted == 0 && closed.Corners == 0 && closed.Collinear == 0)
        {
            return source;
        }

        return [.. closed.Segments.Select(static segment => (Curve)Line.CreateBound(segment.Start, segment.End))];

        XYZ AtCut(XYZ point) => new(point.X, point.Y, cutZ);
    }
}

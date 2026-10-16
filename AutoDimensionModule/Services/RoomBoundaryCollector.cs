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
    private sealed class CollectState(
        ViewPlan view,
        RoomBoundaryElementProbe.Probe probe,
        double cutElevation,
        DimStepState[] steps,
        DimLineContext context)
    {
        public readonly ViewPlan View = view;
        public readonly RoomBoundaryElementProbe.Probe Probe = probe;
        public readonly double CutElevation = cutElevation;
        public readonly DimStepState[] Steps = steps;
        public readonly DimLineContext Context = context;
        public readonly List<PlanWallAxes.Axis> Grids = RoomHoleTargetCollector.CollectGridAxes(view, cutElevation);
        public readonly List<DimLine> Chords = new(100);
        public readonly List<DimLine> Finish = new(100);
        public readonly Dictionary<DimStep, List<DimLine>> ByStep = [];
        public readonly List<DimLine> Result = new(100);
    }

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


    // Шаги комнаты проходят внутри каждой комнаты. Периметр на этих слоях только рисуется.
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) CollectBoundaryLines(
        IEnumerable<Room> rooms,
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimStepState[] steps,
        List<DimLine> perimeter,
        DimLineContext context)
    {
        using SpatialElementBoundaryOptions boundaryOptions = new()
        {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
            StoreFreeBoundaryFaces = true,
        };
        var state = new CollectState(
            view,
            new RoomBoundaryElementProbe.Probe(hosts, DimensionThresholds.RoomSquareMm),
            hosts.CutElevation,
            steps,
            context);
        foreach (DimStepState step in steps)
        {
            state.ByStep[step.Step] = new List<DimLine>(100);
        }

        // Сначала контуры всех помещений (в том числе в RoomOutlines), потом шаги: хвост дотяга находит соседа при любом порядке площадей.
        List<RoomShape> shapes = [.. rooms.Select(room => PrepareRoom(state, room, boundaryOptions))];
        foreach (RoomShape shape in shapes)
        {
            CollectOneRoom(state, shape);
        }

        DimLineJournal.Snap(DimLineStyles.Finish, state.Finish);
        foreach (DimStepState step in steps)
        {
            if (!step.Enabled)
            {
                continue;
            }

            DimLineJournal.Snap(DimLineStyles.Of(step.Step), state.ByStep[step.Step], perimeter);
        }

        return (state.Result, perimeter);
    }

    private static List<DimLine> ApplyRoom(DimStep step, List<DimLine> lines, CollectState state)
    {
        switch (step)
        {
            case DimStep.CornerJoin:
                List<DimLine> stitched = RoomLineCornerJoin.StitchCorners(lines);
                return RoomLineCornerJoin.AttachIds(stitched, state.CutElevation, state.Probe.Intersecting);
            case DimStep.Weight:
                return RoomBoundaryFilter.DropShort(lines);
            case DimStep.RoomMerge:
                return RoomLineMerger.MergeInsideRoom(
                    lines,
                    state.Context,
                    DimensionThresholds.ContourCollinearPerpMm,
                    DimensionThresholds.ContourCollinearPerpMm);
            case DimStep.Offset:
                return RoomOffsetLineBuilder.ApplyOffset(lines, state.Context.GapWalls);
            case DimStep.Extend:
                return RoomLineWallExtender.Extend(lines, state.Grids, state.Context);
            case DimStep.SmallRoom:
                return RoomBoundaryFilter.ApplySmallRoom(lines, state.Context);
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы комнаты.");
        }
    }

    private static void CollectOneRoom(CollectState state, RoomShape shape)
    {
        state.Chords.Clear();
        ProbeRoom(state, shape);

        List<DimLine> lines = RoomBoundaryFilter.MergeFinishChords(state.Chords, state.Context);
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

    // Петли помещения после закрытия разрывов: кривые, полигон и |площадь| каждой; внешняя — max |площадь|.
    private readonly record struct RoomShape(Room Room, RoomRef Ref, List<(List<IList<XYZ>> Curves, List<XYZ> Polygon, double AbsArea)> Loops, int OuterIndex);

    // Петли, RoomRef и регистрация контура помещения: полигон до привязки ElementId, внешний контур — в RoomOutlines.
    private static RoomShape PrepareRoom(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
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

        XYZ center = loopBuffers.Count == 0 || loopBuffers[outerIndex].Polygon.Count < 3
            ? ((LocationPoint)room.Location).Point
            : PlanarMath.Centroid(loopBuffers[outerIndex].Polygon);
        var roomRef = new RoomRef(
            room.Id,
            RoomIsoperimetricArea.From(room.Area, room.Perimeter),
            new XYZ(center.X, center.Y, state.CutElevation))
        {
            ShapeComplexity = RoomShapeComplexity.From([.. loopBuffers.Select(static loop => loop.Polygon)]),
        };

        // Полигон регистрируется до привязки ElementId: winding задаёт внутреннюю нормаль finish-линий.
        List<List<XYZ>> polygonLoops = [.. loopBuffers.Select(static loop => loop.Polygon).Where(static polygon => polygon.Count >= 3)];
        state.Context.References.RegisterRoomBoundary(room.Id, polygonLoops);

        if (polygonLoops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        if (loopBuffers.Count > 0 && loopBuffers[outerIndex].Polygon.Count >= 3)
        {
            state.Context.RoomOutlines.Add(new RoomOutline(roomRef, loopBuffers[outerIndex].Polygon));
        }

        return new RoomShape(room, roomRef, loopBuffers, outerIndex);
    }

    // Хорда делится на части; без Id — Invisible. Петли кроме внешней — дыры (проёмы).
    private static void ProbeRoom(CollectState state, RoomShape shape)
    {
        (Room room, RoomRef roomRef, var loopBuffers, int outerIndex) = shape;
        double minChord = state.View.Document.Application.ShortCurveTolerance;

        for (int idx = 0; idx < loopBuffers.Count; idx++)
        {
            List<IList<XYZ>> curves = loopBuffers[idx].Curves;

            bool isHole = idx != outerIndex;

            foreach (IList<XYZ> points in curves)
            {
                for (int pointIndex = 0; pointIndex < points.Count - 1; pointIndex++)
                {
                    if (ProbeChord(state, room, roomRef, points[pointIndex], points[pointIndex + 1], isHole, minChord) is DimLine line)
                    {
                        state.Chords.Add(line);
                    }
                }
            }
        }
    }

    // Одна хорда — одна линия. Id частей — свои Id линии; вес — лучший, хост — первая часть этого веса.
    private static DimLine? ProbeChord(
        CollectState state,
        Room room,
        RoomRef roomRef,
        XYZ start,
        XYZ end,
        bool isHole,
        double minChord)
    {
        if (start.DistanceTo(end) < minChord)
        {
            return null;
        }

        var pieces = new List<(ElementId Id, BoundaryWeight Weight, string Why)>();
        foreach ((XYZ _, XYZ _, ElementId resolvedId) in state.Probe.Pieces(start, end))
        {
            (BoundaryWeight weight, string why) = ResolveWeight(state, resolvedId, isHole);
            pieces.Add((resolvedId, weight, why));
        }

        if (pieces.Count == 0)
        {
            return null;
        }

        BoundaryWeight combined = pieces.Select(static piece => piece.Weight).Combine();
        (ElementId host, _, string hostWhy) = pieces.First(piece => piece.Weight == combined);
        return RoomOffsetLineBuilder.BuildFinishLine(Line.CreateBound(start, end), room, roomRef, state.CutElevation, state.Context.TraceIds) with
        {
            Weight = combined,
            HostId = host == ElementId.InvalidElementId ? 0 : ElementIdHelper.GetRaw(host),
            WeightWhy = hostWhy,
            OwnBoundaryElementIds = [.. pieces.Select(static piece => piece.Id).Distinct()],
        };
    }

    // Дыра: скрыт/разделитель → Invisible; Auxiliary (колонна, бетон) остаётся; иначе RoomHole.
    private static (BoundaryWeight Weight, string Why) ResolveWeight(CollectState state, ElementId elementId, bool isHole)
    {
        Element? element = state.View.Document.GetElement(elementId);
        (BoundaryWeight weight, string why) = BoundaryWeightResolver.ResolveWithWhy(element, state.View);

        if (!isHole || weight is BoundaryWeight.Invisible or BoundaryWeight.Auxiliary)
        {
            return isHole && weight == BoundaryWeight.Invisible
                ? (BoundaryWeight.Invisible, "проём скрыт/разделитель")
                : (weight, why);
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
    // Уже стык и минимальная длина ребра. CornerJoinMm сюда не ставить: короче порога ребро выбрасывается.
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

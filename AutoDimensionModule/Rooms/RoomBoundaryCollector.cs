using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

internal static class RoomBoundaryCollector
{
    private sealed class CollectState(
        ViewPlan view,
        RoomBoundaryElementProbe.Probe probe,
        double cutElevation,
        DimLineContext context)
    {
        public readonly ViewPlan View = view;
        public readonly RoomBoundaryElementProbe.Probe Probe = probe;
        public readonly double CutElevation = cutElevation;
        public readonly DimLineContext Context = context;
        public readonly List<DimLine> Chords = new(100);
        public int BoundCount;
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

        rooms.Sort(static (left, right) =>
            RoomIsoperimetricArea.Calculate(right.Area, right.Perimeter)
                .CompareTo(RoomIsoperimetricArea.Calculate(left.Area, left.Perimeter)));
        return rooms;
    }

    internal static void PrepareRoomGeometry(ViewPlan view, PlanHostSnapshot hosts, DimLineContext context)
    {
        using SpatialElementBoundaryOptions options = CreateBoundaryOptions();
        var state = new CollectState(view, new RoomBoundaryElementProbe.Probe(hosts, DimensionThresholds.RoomSquareMm),
            hosts.CutElevation, context);
        foreach (Room room in GetRoomsOnLevel(view))
        {
            _ = PrepareRoomBoundary(state, room, options);
        }
    }


    public static RunLines CollectBoundaryLines(
        IEnumerable<Room> rooms,
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimensionAlgorithmSettings settings,
        List<DimLine> perimeter,
        DimLineContext context)
    {
        using SpatialElementBoundaryOptions boundaryOptions = CreateBoundaryOptions();
        var state = new CollectState(
            view,
            new RoomBoundaryElementProbe.Probe(hosts, DimensionThresholds.RoomSquareMm),
            hosts.CutElevation,
            context);

        List<RoomShape> shapes = [.. rooms.Select(room => PrepareRoomBoundary(state, room, boundaryOptions))];
        List<List<DimLine>> roomLines = [.. shapes.Select(shape => BuildRoomLines(state, shape))];

        DimLineJournal.LogStageMessage(DimLineStyles.Rooms, $"rooms: {shapes.Count}, bounds: {state.BoundCount}");
        DimLineJournal.CaptureSnapshot(DimLineStyles.Rooms, [.. roomLines.SelectMany(static lines => lines)]);

        bool extend = settings.IsEnabled(DimStep.Extend);
        if (extend)
        {
            DimensionRunProfile.MeasureDuration(DimensionSettingsCatalog.GetStage(DimStep.Extend).Title, () =>
            {
                var grids = RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation);
                for (int i = 0; i < roomLines.Count; i++)
                {
                    roomLines[i] = RoomLineWallExtender.ExtendLinesToWallsAndGrids(roomLines[i], grids, context);
                }
            });
        }

        (List<List<DimLine>> scoredRooms, List<DimLine> scoredPerimeter) =
            RoomBoundaryFilter.ScoreAllLines(roomLines, perimeter, context);
        if (extend)
        {
            DimLineJournal.CaptureSnapshot(DimLineStyles.Extend, [.. scoredRooms.SelectMany(static lines => lines)], scoredPerimeter);
        }

        // A room cannot absorb a line from another room or the perimeter at DimStep.SmallRoom.
        // Keep already processed rooms current as their spans can grow.
        List<List<DimLine>> filteredRooms = [.. scoredRooms];
        for (int i = 0; i < filteredRooms.Count; i++)
        {
            filteredRooms[i] = RoomBoundaryFilter.FilterSmallRoomLines(filteredRooms[i], context, OccupiedOutsideRoom);

            bool OccupiedOutsideRoom(DimLine joined)
            {
                if (RoomLineMerger.HasOccupant(joined.Span, scoredPerimeter))
                {
                    return true;
                }

                for (int k = 0; k < filteredRooms.Count; k++)
                {
                    if (k != i && RoomLineMerger.HasOccupant(joined.Span, filteredRooms[k]))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        (List<List<DimLine>> handedRooms, List<DimLine> handedPerimeter) =
            RoomIdHandOff.Apply(filteredRooms, scoredPerimeter, context);

        (List<DimLine> finalRooms, List<DimLine> finalPerimeter) =
            RoomBoundaryFilter.RefreshCrossPlanCrowding([.. handedRooms.SelectMany(static lines => lines)], handedPerimeter, context);
        return new RunLines(finalRooms, finalPerimeter);
    }

    private static List<DimLine> BuildRoomLines(CollectState state, RoomShape shape)
    {
        state.Chords.Clear();
        CollectRoomChords(state, shape);

        List<DimLine> lines = RoomBoundaryFilter.MergeFinishChords(state.Chords, state.Context);
        state.BoundCount += lines.Count;
        lines = RoomLineCornerJoin.StitchCorners(lines);
        lines = RoomLineCornerJoin.AttachIds(lines, state.CutElevation, state.Probe.FindIntersectingElements);
        lines = RoomBoundaryFilter.DropShort(lines);
        lines = RoomOffsetLineBuilder.ApplyOffset(lines, state.Context);
        return RoomBoundaryFilter.MergeShiftedLines(lines, state.Context);
    }

    private readonly record struct RoomShape(Room Room, RoomRef Ref, List<(List<IList<XYZ>> Curves, List<XYZ> Polygon, double AbsArea)> Loops, int OuterIndex);

    private static SpatialElementBoundaryOptions CreateBoundaryOptions() => new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static RoomShape PrepareRoomBoundary(CollectState state, Room room, SpatialElementBoundaryOptions boundaryOptions)
    {
        IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, boundaryOptions, cleanCurves: true) ?? Array.Empty<CurveLoop>();

        var loopBuffers = new List<(List<IList<XYZ>> Curves, List<XYZ> Polygon, double AbsArea)>(curveLoops.Count);

        foreach (CurveLoop curveLoop in curveLoops)
        {
            var polygon = new List<XYZ>();
            var curves = new List<IList<XYZ>>();

            foreach (Curve curve in CloseIfcLoop(curveLoop, state.CutElevation))
            {
                IList<XYZ> points = [.. curve.Tessellate().Select(point => new XYZ(point.X, point.Y, state.CutElevation))];
                AppendPolygonPoints(points, polygon);
                curves.Add(points);
            }

            double absArea = polygon.Count < 3 ? 0 : Math.Abs(PlanarMath.SignedArea(polygon));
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

        double areaFtSq = RoomIsoperimetricArea.Calculate(room.Area, room.Perimeter);
        XYZ? center = loopBuffers.Count > 0 && loopBuffers[outerIndex].Polygon.Count >= 3
            ? PlanarMath.Centroid(loopBuffers[outerIndex].Polygon) : null;
        XYZ? centerWithHoles = center is not null && loopBuffers.Count > 1
            && RoomIsoperimetricArea.Classify(UnitManager.FootSqToMeterSq(areaFtSq)) == RoomSize.Large
            ? RoomOutline.CentroidWithHoles(center, bestArea, loopBuffers.Where((_, i) => i != outerIndex)
                .Select(static loop => ((IReadOnlyList<XYZ>)loop.Polygon, loop.AbsArea)))
            : null;
        var roomRef = new RoomRef(room.Id, areaFtSq)
        {
            Center = center,
            CenterWithHoles = centerWithHoles,
        };

        List<List<XYZ>> polygonLoops = [.. loopBuffers.Select(static loop => loop.Polygon).Where(static polygon => polygon.Count >= 3)];


        if (polygonLoops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, polygonLoops);
        }

        if (loopBuffers.Count > 0 && loopBuffers[outerIndex].Polygon.Count >= 3)
        {
            state.Context.RoomOutlines[ElementIdHelper.GetRaw(roomRef.Id)] = new RoomOutline(roomRef, polygonLoops);
        }

        return new RoomShape(room, roomRef, loopBuffers, outerIndex);
    }

    private static void CollectRoomChords(CollectState state, RoomShape shape)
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
                    if (CreateProbedChord(state, room, roomRef, points[pointIndex], points[pointIndex + 1], isHole, minChord) is DimLine line)
                    {
                        state.Chords.Add(line);
                    }
                }
            }
        }
    }

    private static DimLine? CreateProbedChord(
        CollectState state,
        Room room,
        RoomRef roomRef,
        XYZ start,
        XYZ end,
        bool isHole,
        double minChord)
    {
        if (PlanarMath.DistanceXy(start, end) < minChord)
        {
            return null;
        }

        var votes = new Dictionary<long, BoundaryWeightVote>();
        foreach ((XYZ _, XYZ _, ElementId resolvedId) in state.Probe.SplitIntoProbedPieces(start, end))
        {
            (BoundaryWeight pieceWeight, string pieceWhy) = ResolveBoundaryWeight(state, resolvedId, isHole);
            votes[ElementIdHelper.GetRaw(resolvedId)] = new BoundaryWeightVote(pieceWeight, pieceWhy);
        }

        if (votes.Count == 0)
        {
            return null;
        }

        // Вес линии: голосование элементов хорды (Docs/AutoDimension-Model.md, «Вес грани»).
        (BoundaryWeight weight, long hostId, string why) = BoundaryWeightExtensions.ElectLineWeight(votes, 0)
            ?? (BoundaryWeight.Invisible, 0, string.Empty);
        return RoomOffsetLineBuilder.BuildFinishLine(Line.CreateBound(start, end), room, roomRef, state.CutElevation, state.Context.TraceIds) with
        {
            Weight = weight,
            HostId = hostId,
            WeightWhy = why,
            OwnBoundaryElementIds = [.. votes.Keys.Select(ElementIdHelper.Create).Where(static id => id != ElementId.InvalidElementId)],
            ElementWeights = votes,
        };
    }

    private static (BoundaryWeight Weight, string Why) ResolveBoundaryWeight(CollectState state, ElementId elementId, bool isHole)
    {
        Element? element = state.View.Document.GetElement(elementId);
        (BoundaryWeight weight, string why) = BoundaryWeightResolver.ResolveWeightWithReason(element, state.View);

        if (!isHole || weight is BoundaryWeight.Invisible or BoundaryWeight.Auxiliary)
        {
            return isHole && weight == BoundaryWeight.Invisible
                ? (BoundaryWeight.Invisible, "opening hidden or separator")
                : (weight, why);
        }

        return (BoundaryWeight.RoomHole, "visible opening");
    }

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

        List<PlanarSegment> segments = [.. source.Select(curve => new PlanarSegment(AtCutElevation(curve.GetEndPoint(0)), AtCutElevation(curve.GetEndPoint(1))))];

        LoopGapCloseResult closed = LoopGapCloser.Close(segments, IfcGapLimitFt, _ifcConnectedFt, _ifcParallelSin, IfcCollinearPerpFt, IfcLoopIntersectionEpsilon);

        if (closed.Inserted == 0 && closed.Corners == 0 && closed.Collinear == 0)
        {
            return source;
        }

        return [.. closed.Segments.Select(static segment => (Curve)Line.CreateBound(segment.Start, segment.End))];

        XYZ AtCutElevation(XYZ point) => new(point.X, point.Y, cutZ);
    }

}

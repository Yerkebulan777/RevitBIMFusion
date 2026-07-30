using AutoDimensionModule.Core;
using AutoDimensionTopology;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourBuilder
{
    private const double GeometryEpsilon = 1e-9;
    private const double IntersectionTolerance = 1e-7;

    internal sealed record GraphStats(int CandidateWalls, int SourceWalls, TopologyStats Topology, int FacadeAxisFallbacks);

    internal enum ContourGeometry
    {
        None,
        Facade,
        Axis
    }

    internal sealed record BuildResult(List<Line> Lines, GraphStats Graph, int SelectedSides, ContourGeometry Geometry);

    private sealed record WallAxis(Wall Wall, Line Line, XYZ Direction, XYZ Perpendicular);

    private sealed record FacadeSide(Wall? Wall, XYZ Origin, XYZ Direction, XYZ GraphStart, XYZ GraphEnd);

    private sealed record FacadeKey(ElementId WallId, int OutwardSide);

    private sealed record FacadeSideResult(List<FacadeSide> Sides, int AxisFallbacks);

    private sealed record FacadeContourResult(List<Line> Lines, int AxisFallbacks);

    internal static BuildResult Build(IReadOnlyList<Wall> candidateWalls, IReadOnlyList<Wall> allWalls, GridFloodFill outsideGrid, View view, ILogger? logger = null)
    {
        List<WallAxis> axes = CollectAxes(allWalls);
        var candidateIds = new HashSet<ElementId>(candidateWalls.Select(static wall => wall.Id));

        if (axes.Count == 0)
        {
            logger?.LogWarning("Контур периметра: нет прямолинейных стен");
            return EmptyResult(candidateIds.Count);
        }

        double vertexTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm);
        var topologySegments = new List<TopologyInputSegment>(axes.Count);

        foreach (WallAxis axis in axes)
        {
            topologySegments.Add(new TopologyInputSegment(
                ToTopologySegment(axis),
                candidateIds.Contains(axis.Wall.Id)));
        }

        var topologyOptions = new TopologyBuildOptions(
            vertexTolerance,
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
            outsideGrid.CellSize);
        TopologyBuildResult topology = TopologyBuilder.Build(
            topologySegments,
            topologyOptions,
            (point, normal, halfWidth) =>
            {
                double probeOffset = outsideGrid.ProbeOffset(halfWidth);
                XYZ probe = ToXyz(point) + (ToXyz(normal) * probeOffset);
                return outsideGrid.IsOutside(probe.X, probe.Y);
            });
        TopologyStats topologyStats = topology.Stats;

        if (topology.ExteriorCycle is null)
        {
            LogMissingExteriorCycle(topologyStats, axes.Count, logger);
            return new BuildResult(
                [],
                new GraphStats(candidateIds.Count, axes.Count, topologyStats, 0),
                0,
                ContourGeometry.None);
        }

        Dictionary<long, Wall> wallsById = allWalls.ToDictionary(wall => GetRawElementId(wall.Id));
        FacadeContourResult facadeResult = BuildFacadeContour(
            topology.ExteriorCycle,
            wallsById,
            view,
            vertexTolerance,
            logger);
        List<Line> facadeContour = facadeResult.Lines;
        var graphStats = new GraphStats(candidateIds.Count, axes.Count, topologyStats, facadeResult.AxisFallbacks);

        if (IsValidContour(facadeContour, vertexTolerance))
        {
            if (!HasOutsideMajority(facadeContour, outsideGrid))
            {
                logger?.LogWarning("Контур периметра: фасадный контур расходится с grid, topology-цикл сохранён");
            }

            return new BuildResult(facadeContour, graphStats, facadeContour.Count, ContourGeometry.Facade);
        }

        List<Line> axisContour = BuildAxisContour(topology.ExteriorCycle, view, vertexTolerance, logger);

        if (IsValidContour(axisContour, vertexTolerance))
        {
            logger?.LogWarning("Контур периметра: фасад не собран, рисуется замкнутый осевой цикл");
            return new BuildResult(axisContour, graphStats, axisContour.Count, ContourGeometry.Axis);
        }

        return new BuildResult([], graphStats, 0, ContourGeometry.None);
    }


    private static List<WallAxis> CollectAxes(IReadOnlyList<Wall> walls)
    {
        var axes = new List<WallAxis>(walls.Count);

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve { Curve: Line line } || line.Length < GeometryEpsilon)
            {
                continue;
            }

            XYZ direction = new XYZ(line.Direction.X, line.Direction.Y, 0);

            if (direction.IsZeroLength())
            {
                continue;
            }

            direction = direction.Normalize();
            XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction).Normalize();
            axes.Add(new WallAxis(wall, line, direction, perpendicular));
        }

        return axes;
    }


    private static TopologySegment ToTopologySegment(WallAxis axis) =>
        new(
            GetRawElementId(axis.Wall.Id),
            new TopologyPoint(axis.Line.GetEndPoint(0).X, axis.Line.GetEndPoint(0).Y),
            new TopologyPoint(axis.Line.GetEndPoint(1).X, axis.Line.GetEndPoint(1).Y),
            new TopologyPoint(axis.Perpendicular.X, axis.Perpendicular.Y),
            axis.Wall.Width * 0.5);


    private static XYZ ToXyz(TopologyPoint point) => new(point.X, point.Y, 0);


    private static BuildResult EmptyResult(int candidateWalls) =>
        new([], new GraphStats(candidateWalls, 0, TopologyStats.Empty, 0), 0, ContourGeometry.None);

    private static void LogMissingExteriorCycle(TopologyStats stats, int sourceWalls, ILogger? logger)
    {
        logger?.LogWarning(
            "Контур периметра: внешний замкнутый цикл не найден — стен={Walls}, пересечений={Intersections}, контактов={Contacts}, контактовОтклонено={RejectedContacts}, дублей={Duplicates}, мостов={Bridged}, deg1доPrune={Degree1}, ветвей={Pruned}, graphBridges={GraphBridges}, граней={Faces}, компонент={Components}, gridРасхождений={GridDisagreements}",
            sourceWalls,
            stats.PlanarIntersections,
            stats.AcceptedContacts,
            stats.RejectedContacts,
            stats.DuplicateEdges,
            stats.BridgedGaps,
            stats.Degree1BeforePrune,
            stats.PrunedEdges,
            stats.RemovedGraphBridges,
            stats.Faces,
            stats.CyclicComponents,
            stats.GridDisagreements);
    }


    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif




    private static FacadeContourResult BuildFacadeContour(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, double tolerance, ILogger? logger)
    {
        FacadeSideResult result = BuildFacadeSides(cycle, wallsById, view, logger);
        List<FacadeSide> sides = result.Sides;

        if (sides.Count != cycle.Edges.Count)
        {
            return new FacadeContourResult([], result.AxisFallbacks);
        }

        sides = MergeCollinearSides(sides, tolerance);

        if (sides.Count < 3)
        {
            logger?.LogWarning("Контур периметра: после объединения осталось сторон={Sides}", sides.Count);
            return new FacadeContourResult([], result.AxisFallbacks);
        }

        return new FacadeContourResult(
            BuildContourFromFacadeSides(sides, view, tolerance, logger),
            result.AxisFallbacks);
    }


    private static List<Line> BuildAxisContour(TopologyCycle cycle, View view, double tolerance, ILogger? logger)
    {
        var sides = new List<FacadeSide>(cycle.Edges.Count);

        foreach (TopologyOrientedEdge oriented in cycle.Edges)
        {
            XYZ start = ToXyz(oriented.Start);
            XYZ end = ToXyz(oriented.End);
            XYZ direction = (end - start).Normalize();

            if (direction.IsZeroLength())
            {
                logger?.LogWarning("Контур периметра: вырожденная сторона осевого fallback");
                return [];
            }

            sides.Add(new FacadeSide(null, start, direction, start, end));
        }

        sides = MergeCollinearSides(sides, tolerance);
        return BuildContourFromFacadeSides(sides, view, tolerance, logger);
    }


    private static List<Line> BuildContourFromFacadeSides(
        IReadOnlyList<FacadeSide> sides,
        View view,
        double tolerance,
        ILogger? logger)
    {
        var corners = new List<XYZ>(sides.Count);

        for (int index = 0; index < sides.Count; index++)
        {
            FacadeSide previous = sides[(index - 1 + sides.Count) % sides.Count];
            FacadeSide current = sides[index];

            if (!TryGetCorner(previous, current, view.Origin.Z, tolerance, out XYZ corner))
            {
                ElementId previousId = previous.Wall?.Id ?? ElementId.InvalidElementId;
                ElementId currentId = current.Wall?.Id ?? ElementId.InvalidElementId;
                logger?.LogWarning(
                    "Контур периметра: соседние фасадные линии стен {PreviousId}/{CurrentId} не образуют угол",
                    previousId,
                    currentId);
                return [];
            }

            corners.Add(corner);
        }

        var contour = new List<Line>(corners.Count);
        double shortCurve = view.Document.Application.ShortCurveTolerance;

        for (int index = 0; index < corners.Count; index++)
        {
            XYZ start = corners[index];
            XYZ end = corners[(index + 1) % corners.Count];
            double length = start.DistanceTo(end);

            if (!IsValidPoint(start) || !IsValidPoint(end) || length < shortCurve)
            {
                logger?.LogWarning(
                    "Контур периметра: недопустимая сторона, индекс={Index}, длина={LengthMm:F1} мм",
                    index,
                    UnitManager.FootToMm(length));
                return [];
            }

            contour.Add(Line.CreateBound(start, end));
        }

        if (contour.Count < 3)
        {
            logger?.LogWarning("Контур периметра: после построения осталось сторон={Sides}", contour.Count);
            return [];
        }

        return contour;
    }


    private static double CalculateContourArea(IReadOnlyList<Line> contour)
    {
        double twiceArea = 0;

        for (int index = 0; index < contour.Count; index++)
        {
            XYZ current = contour[index].GetEndPoint(0);
            XYZ next = contour[(index + 1) % contour.Count].GetEndPoint(0);
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea * 0.5;
    }


    private static bool HasOutsideMajority(IReadOnlyList<Line> contour, GridFloodFill outsideGrid)
    {
        double area = CalculateContourArea(contour);
        double outsideLength = 0;
        double insideLength = 0;

        foreach (Line line in contour)
        {
            XYZ start = line.GetEndPoint(0);
            XYZ segment = line.GetEndPoint(1) - start;
            XYZ direction = new XYZ(segment.X, segment.Y, 0).Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = area > 0 ? left.Negate() : left;
            int samples = Math.Max(1, (int)Math.Ceiling(segment.GetLength() / outsideGrid.CellSize));
            double sampleLength = segment.GetLength() / samples;

            for (int index = 0; index < samples; index++)
            {
                XYZ point = start + (segment * ((index + 0.5) / samples));
                XYZ probe = point + (outward * outsideGrid.CellSize);

                if (outsideGrid.IsOutside(probe.X, probe.Y))
                {
                    outsideLength += sampleLength;
                }
                else
                {
                    insideLength += sampleLength;
                }
            }
        }

        return outsideLength > insideLength;
    }


    private static FacadeSideResult BuildFacadeSides(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, ILogger? logger)
    {
        var sides = new List<FacadeSide>(cycle.Edges.Count);
        var faceCenters = new Dictionary<FacadeKey, XYZ>();
        int axisFallbacks = 0;

        foreach (TopologyOrientedEdge oriented in cycle.Edges)
        {
            if (!wallsById.TryGetValue(oriented.Segment.SourceId, out Wall? wall))
            {
                logger?.LogWarning("Контур периметра: стена {WallId} для topology-рёбер не найдена", oriented.Segment.SourceId);
                return new FacadeSideResult([], axisFallbacks);
            }

            XYZ direction = ToXyz(oriented.End - oriented.Start).Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = cycle.Area > 0 ? left.Negate() : left;
            int outwardSide = outward.DotProduct(ToXyz(oriented.Segment.Perpendicular)) >= 0 ? 1 : -1;
            var key = new FacadeKey(wall.Id, outwardSide);
            XYZ faceCenter;

            if (faceCenters.TryGetValue(key, out XYZ? cachedFaceCenter))
            {
                faceCenter = cachedFaceCenter;
            }
            else if (!WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
                         wall,
                         outward,
                         out _,
                         out faceCenter))
            {
                if (wall.Location is not LocationCurve { Curve: Line axis })
                {
                    logger?.LogWarning("Контур периметра: наружная грань и прямая ось стены {WallId} не найдены", wall.Id);
                    return new FacadeSideResult([], axisFallbacks);
                }

                faceCenter = axis.Evaluate(0.5, true) + (outward * (wall.Width * 0.5));
                axisFallbacks++;
                faceCenters.Add(key, faceCenter);
            }
            else
            {
                faceCenters.Add(key, faceCenter);
            }

            var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
            sides.Add(new FacadeSide(wall, facadeOrigin, direction, ToXyz(oriented.Start), ToXyz(oriented.End)));
        }

        return new FacadeSideResult(sides, axisFallbacks);
    }


    private static List<FacadeSide> MergeCollinearSides(IReadOnlyList<FacadeSide> sides, double tolerance)
    {
        var merged = new List<FacadeSide>(sides.Count);

        foreach (FacadeSide side in sides)
        {
            if (merged.Count > 0 && CanMerge(merged[^1], side, tolerance))
            {
                FacadeSide previous = merged[^1];
                merged[^1] = new FacadeSide(
                    previous.Wall,
                    previous.Origin,
                    previous.Direction,
                    previous.GraphStart,
                    side.GraphEnd);
            }
            else
            {
                merged.Add(side);
            }
        }

        if (merged.Count > 1 && CanMerge(merged[^1], merged[0], tolerance))
        {
            FacadeSide last = merged[^1];
            FacadeSide first = merged[0];
            merged[0] = new FacadeSide(
                first.Wall,
                first.Origin,
                first.Direction,
                last.GraphStart,
                first.GraphEnd);
            merged.RemoveAt(merged.Count - 1);
        }

        return merged;
    }


    private static bool CanMerge(FacadeSide left, FacadeSide right, double tolerance)
    {
        if (left.Direction.DotProduct(right.Direction) < 1 - GeometryEpsilon)
        {
            return false;
        }

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(left.Direction);
        return Math.Abs((right.Origin - left.Origin).DotProduct(perpendicular)) <= tolerance;
    }


    private static bool TryGetCorner(FacadeSide previous, FacadeSide current, double elevation, double tolerance, out XYZ corner)
    {
        double denominator = Cross2D(previous.Direction, current.Direction);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            XYZ perpendicular = XYZ.BasisZ.CrossProduct(current.Direction);

            if (Math.Abs((previous.Origin - current.Origin).DotProduct(perpendicular)) > tolerance)
            {
                corner = null!;
                return false;
            }

            double projection = (current.GraphStart - current.Origin).DotProduct(current.Direction);
            XYZ point = current.Origin + (current.Direction * projection);
            corner = new XYZ(point.X, point.Y, elevation);
            return true;
        }

        XYZ delta = current.Origin - previous.Origin;
        double parameter = Cross2D(delta, current.Direction) / denominator;
        XYZ intersection = previous.Origin + (previous.Direction * parameter);
        corner = new XYZ(intersection.X, intersection.Y, elevation);
        return true;
    }


    private static bool IsValidContour(IReadOnlyList<Line> contour, double tolerance) =>
        contour.Count >= 3
        && IsClosed(contour, tolerance)
        && !HasSelfIntersection(contour);


    private static bool IsClosed(IReadOnlyList<Line> contour, double tolerance)
    {
        if (contour.Count < 3)
        {
            return false;
        }

        for (int index = 0; index < contour.Count; index++)
        {
            XYZ end = contour[index].GetEndPoint(1);
            XYZ nextStart = contour[(index + 1) % contour.Count].GetEndPoint(0);

            if (end.DistanceTo(nextStart) > tolerance)
            {
                return false;
            }
        }

        return true;
    }


    private static bool HasSelfIntersection(IReadOnlyList<Line> contour)
    {
        for (int leftIndex = 0; leftIndex < contour.Count; leftIndex++)
        {
            for (int rightIndex = leftIndex + 1; rightIndex < contour.Count; rightIndex++)
            {
                bool adjacent = rightIndex == leftIndex + 1
                    || (leftIndex == 0 && rightIndex == contour.Count - 1);

                if (adjacent)
                {
                    if (HasAdjacentOverlap(contour[leftIndex], contour[rightIndex]))
                    {
                        return true;
                    }

                    continue;
                }

                if (SegmentsIntersect2D(contour[leftIndex], contour[rightIndex], IntersectionTolerance))
                {
                    return true;
                }
            }
        }

        return false;
    }


    private static bool HasAdjacentOverlap(Line left, Line right)
    {
        XYZ leftDirection = left.Direction;
        XYZ rightDirection = right.Direction;
        return Math.Abs(Cross2D(leftDirection, rightDirection)) <= GeometryEpsilon
            && leftDirection.DotProduct(rightDirection) < 0;
    }


    private static bool SegmentsIntersect2D(Line left, Line right, double tolerance)
    {
        XYZ leftStart = left.GetEndPoint(0);
        XYZ rightStart = right.GetEndPoint(0);
        XYZ leftVector = left.GetEndPoint(1) - leftStart;
        XYZ rightVector = right.GetEndPoint(1) - rightStart;
        double denominator = Cross2D(leftVector, rightVector);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            XYZ direction = leftVector.Normalize();

            if (DistanceToInfiniteLine(rightStart, leftStart, direction) > tolerance)
            {
                return false;
            }

            double rightStartProjection = (rightStart - leftStart).DotProduct(direction);
            double rightEndProjection = (right.GetEndPoint(1) - leftStart).DotProduct(direction);
            double overlapStart = Math.Max(0, Math.Min(rightStartProjection, rightEndProjection));
            double overlapEnd = Math.Min(left.Length, Math.Max(rightStartProjection, rightEndProjection));
            return overlapStart <= overlapEnd + tolerance;
        }

        XYZ delta = rightStart - leftStart;
        double leftParameter = Cross2D(delta, rightVector) / denominator;
        double rightParameter = Cross2D(delta, leftVector) / denominator;
        double leftTolerance = tolerance / left.Length;
        double rightTolerance = tolerance / right.Length;
        return leftParameter >= -leftTolerance
            && leftParameter <= 1 + leftTolerance
            && rightParameter >= -rightTolerance
            && rightParameter <= 1 + rightTolerance;
    }


    private static bool IsValidPoint(XYZ point) =>
        !double.IsNaN(point.X)
        && !double.IsNaN(point.Y)
        && !double.IsNaN(point.Z)
        && !double.IsInfinity(point.X)
        && !double.IsInfinity(point.Y)
        && !double.IsInfinity(point.Z)
        && XYZ.IsWithinLengthLimits(point);


    private static double Cross2D(XYZ left, XYZ right) => (left.X * right.Y) - (left.Y * right.X);


    private static double DistanceToInfiniteLine(XYZ point, XYZ origin, XYZ direction) =>
        Math.Abs(Cross2D(point - origin, direction));


}

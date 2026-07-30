using AutoDimensionModule.Core;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Строит замкнутый контур наружных фасадных граней по flood-fill границе здания.</summary>
public static class PerimeterContourBuilder
{
    private const double GeometryEpsilon = 1e-9;

    private sealed record WallAxis(Wall Wall, Line Line, XYZ Direction, XYZ Perpendicular);

    private sealed record AxisPiece(Wall Wall, XYZ Start, XYZ End, XYZ Perpendicular);

    private sealed record ContourGraph(List<GraphNode> Nodes, List<GraphEdge> Edges);

    private sealed record OrientedEdge(GraphEdge Edge, GraphNode Start, GraphNode End);

    private sealed record ContourCycle(List<OrientedEdge> Edges, double Area);

    private sealed record FacadeSide(Wall Wall, XYZ Origin, XYZ Direction, XYZ GraphStart, XYZ GraphEnd);

    private sealed record FacadeKey(ElementId WallId, int OutwardSide);

    private sealed class GraphNode(XYZ point)
    {
        public XYZ Point { get; } = point;

        public List<GraphEdge> Edges { get; } = [];
    }

    private sealed class GraphEdge(AxisPiece piece, GraphNode start, GraphNode end)
    {
        public AxisPiece Piece { get; } = piece;

        public GraphNode Start { get; } = start;

        public GraphNode End { get; } = end;

        public bool Active { get; set; } = true;

        public GraphNode Other(GraphNode node) => ReferenceEquals(node, Start) ? End : Start;
    }

    private sealed class NodeIndex(double tolerance)
    {
        private readonly Dictionary<(long X, long Y), List<GraphNode>> _buckets = [];

        public List<GraphNode> Nodes { get; } = [];

        public GraphNode GetOrCreate(XYZ point)
        {
            (long x, long y) = GetBucket(point);

            for (long offsetX = -1; offsetX <= 1; offsetX++)
            {
                for (long offsetY = -1; offsetY <= 1; offsetY++)
                {
                    if (!_buckets.TryGetValue((x + offsetX, y + offsetY), out List<GraphNode>? bucket))
                    {
                        continue;
                    }

                    foreach (GraphNode node in bucket)
                    {
                        if (Distance2D(node.Point, point) <= tolerance)
                        {
                            return node;
                        }
                    }
                }
            }

            var created = new GraphNode(point);
            Nodes.Add(created);

            if (!_buckets.TryGetValue((x, y), out List<GraphNode>? targetBucket))
            {
                targetBucket = [];
                _buckets.Add((x, y), targetBucket);
            }

            targetBucket.Add(created);
            return created;
        }


        private (long X, long Y) GetBucket(XYZ point) => (
            (long)Math.Floor(point.X / tolerance),
            (long)Math.Floor(point.Y / tolerance));
    }


    /// <summary>Возвращает стороны одного внешнего контура; пустой список означает неоднозначную геометрию.</summary>
    public static List<Line> Build(IReadOnlyList<Wall> candidateWalls, IReadOnlyList<Wall> allWalls, GridFloodFill outsideGrid, View view, ILogger? logger = null)
    {
        List<WallAxis> allAxes = CollectAxes(allWalls);
        var candidateIds = new HashSet<ElementId>(candidateWalls.Select(static wall => wall.Id));
        List<WallAxis> candidateAxes = [.. allAxes.Where(axis => candidateIds.Contains(axis.Wall.Id))];

        if (candidateAxes.Count == 0)
        {
            logger?.LogWarning("Контур периметра: нет прямолинейных стен-кандидатов");
            return [];
        }

        List<AxisPiece> pieces = BuildExteriorPieces(candidateAxes, allAxes, outsideGrid);
        double vertexTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);
        ContourGraph graph = BuildGraph(pieces, vertexTolerance);
        int prunedEdges = PruneDeadEnds(graph);
        List<ContourCycle> cycles = FindCycles(graph, outsideGrid);

        logger?.LogInformation(
            "Контур периметра: стен={Walls}, наружных подотрезков={Pieces}, удалено тупиков={Pruned}, циклов={Cycles}",
            candidateAxes.Count,
            pieces.Count,
            prunedEdges,
            cycles.Count);

        if (cycles.Count == 0)
        {
            logger?.LogWarning("Контур периметра: внешний замкнутый цикл не найден");
            return [];
        }

        ContourCycle outerCycle = cycles[0];

        for (int index = 1; index < cycles.Count; index++)
        {
            if (Math.Abs(cycles[index].Area) > Math.Abs(outerCycle.Area))
            {
                outerCycle = cycles[index];
            }
        }

        List<Line> contour = BuildFacadeContour(outerCycle, view, vertexTolerance, logger);

        if (contour.Count == 0)
        {
            logger?.LogWarning("Контур периметра: фасадный цикл не построен");
        }

        return contour;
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


    private static List<AxisPiece> BuildExteriorPieces(IReadOnlyList<WallAxis> candidateAxes, IReadOnlyList<WallAxis> allAxes, GridFloodFill outsideGrid)
    {
        var pieces = new List<AxisPiece>();

        foreach (WallAxis axis in candidateAxes)
        {
            List<double> splitParameters = BuildSplitParameters(axis, allAxes, outsideGrid);

            for (int index = 0; index < splitParameters.Count - 1; index++)
            {
                double startParameter = splitParameters[index];
                double endParameter = splitParameters[index + 1];

                if (endParameter - startParameter < GeometryEpsilon)
                {
                    continue;
                }

                double middleParameter = (startParameter + endParameter) * 0.5;
                XYZ middle = axis.Line.Evaluate(middleParameter, true);
                double probeOffset = outsideGrid.ProbeOffset(axis.Wall.Width * 0.5);
                XYZ plusProbe = middle + (axis.Perpendicular * probeOffset);
                XYZ minusProbe = middle - (axis.Perpendicular * probeOffset);
                bool plusOutside = outsideGrid.IsOutside(plusProbe.X, plusProbe.Y);
                bool minusOutside = outsideGrid.IsOutside(minusProbe.X, minusProbe.Y);

                if (!plusOutside && !minusOutside)
                {
                    continue;
                }

                XYZ start = axis.Line.Evaluate(startParameter, true);
                XYZ end = axis.Line.Evaluate(endParameter, true);
                pieces.Add(new AxisPiece(axis.Wall, start, end, axis.Perpendicular));
            }
        }

        return pieces;
    }


    private static List<double> BuildSplitParameters(WallAxis axis, IReadOnlyList<WallAxis> allAxes, GridFloodFill outsideGrid)
    {
        List<double> parameters = [0, 1];
        int gridSegments = Math.Max(1, (int)Math.Ceiling(axis.Line.Length / outsideGrid.CellSize));

        for (int index = 1; index < gridSegments; index++)
        {
            parameters.Add(index / (double)gridSegments);
        }

        foreach (WallAxis other in allAxes)
        {
            if (other.Wall.Id == axis.Wall.Id)
            {
                continue;
            }

            AddIntersectionParameters(axis, other, parameters);
        }

        parameters.Sort();
        var unique = new List<double>(parameters.Count);

        foreach (double parameter in parameters)
        {
            double clamped = Math.Max(0, Math.Min(1, parameter));

            if (unique.Count == 0 || clamped - unique[^1] > GeometryEpsilon)
            {
                unique.Add(clamped);
            }
        }

        return unique;
    }


    private static void AddIntersectionParameters(WallAxis axis, WallAxis other, List<double> parameters)
    {
        XYZ start = axis.Line.GetEndPoint(0);
        XYZ otherStart = other.Line.GetEndPoint(0);
        XYZ axisVector = axis.Line.GetEndPoint(1) - start;
        XYZ otherVector = other.Line.GetEndPoint(1) - otherStart;
        double denominator = Cross2D(axisVector, otherVector);
        double tolerance = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            if (DistanceToInfiniteLine(otherStart, start, axis.Direction) > tolerance)
            {
                return;
            }

            AddProjectedParameter(axis, other.Line.GetEndPoint(0), parameters, tolerance);
            AddProjectedParameter(axis, other.Line.GetEndPoint(1), parameters, tolerance);
            return;
        }

        XYZ delta = otherStart - start;
        double axisParameter = Cross2D(delta, otherVector) / denominator;
        double otherParameter = Cross2D(delta, axisVector) / denominator;
        double axisTolerance = tolerance / axis.Line.Length;
        double otherTolerance = tolerance / other.Line.Length;

        if (axisParameter >= -axisTolerance
            && axisParameter <= 1 + axisTolerance
            && otherParameter >= -otherTolerance
            && otherParameter <= 1 + otherTolerance)
        {
            parameters.Add(axisParameter);
        }
    }


    private static void AddProjectedParameter(WallAxis axis, XYZ point, List<double> parameters, double tolerance)
    {
        XYZ start = axis.Line.GetEndPoint(0);
        double projection = (point - start).DotProduct(axis.Direction);
        double parameter = projection / axis.Line.Length;
        double parameterTolerance = tolerance / axis.Line.Length;

        if (parameter >= -parameterTolerance && parameter <= 1 + parameterTolerance)
        {
            parameters.Add(parameter);
        }
    }


    private static ContourGraph BuildGraph(IReadOnlyList<AxisPiece> pieces, double tolerance)
    {
        var nodeIndex = new NodeIndex(tolerance);
        var edges = new List<GraphEdge>(pieces.Count);

        foreach (AxisPiece piece in pieces)
        {
            GraphNode start = nodeIndex.GetOrCreate(piece.Start);
            GraphNode end = nodeIndex.GetOrCreate(piece.End);

            if (ReferenceEquals(start, end))
            {
                continue;
            }

            var edge = new GraphEdge(piece, start, end);
            start.Edges.Add(edge);
            end.Edges.Add(edge);
            edges.Add(edge);
        }

        return new ContourGraph(nodeIndex.Nodes, edges);
    }


    private static int PruneDeadEnds(ContourGraph graph)
    {
        var queue = new Queue<GraphNode>();

        foreach (GraphNode node in graph.Nodes)
        {
            if (ActiveDegree(node) <= 1)
            {
                queue.Enqueue(node);
            }
        }

        int removed = 0;

        while (queue.Count > 0)
        {
            GraphNode node = queue.Dequeue();
            GraphEdge? activeEdge = null;

            foreach (GraphEdge edge in node.Edges)
            {
                if (edge.Active)
                {
                    activeEdge = edge;
                    break;
                }
            }

            if (activeEdge is null || ActiveDegree(node) > 1)
            {
                continue;
            }

            activeEdge.Active = false;
            removed++;
            GraphNode neighbor = activeEdge.Other(node);

            if (ActiveDegree(neighbor) <= 1)
            {
                queue.Enqueue(neighbor);
            }
        }

        return removed;
    }


    private static int ActiveDegree(GraphNode node)
    {
        int degree = 0;

        foreach (GraphEdge edge in node.Edges)
        {
            if (edge.Active)
            {
                degree++;
            }
        }

        return degree;
    }


    private static List<ContourCycle> FindCycles(ContourGraph graph, GridFloodFill outsideGrid)
    {
        var cycles = new List<ContourCycle>();
        var visited = new HashSet<GraphEdge>();

        foreach (GraphEdge edge in graph.Edges)
        {
            if (!edge.Active || visited.Contains(edge))
            {
                continue;
            }

            List<OrientedEdge>? oriented = TryWalkCycle(edge, visited);

            if (oriented is null)
            {
                continue;
            }

            double area = CalculateArea(oriented);

            if (Math.Abs(area) > GeometryEpsilon && IsOutsideCycle(oriented, area, outsideGrid))
            {
                cycles.Add(new ContourCycle(oriented, area));
            }
        }

        return cycles;
    }


    private static List<OrientedEdge>? TryWalkCycle(GraphEdge startEdge, HashSet<GraphEdge> visited)
    {
        var localVisited = new HashSet<GraphEdge>();
        var oriented = new List<OrientedEdge>();
        GraphNode startNode = startEdge.Start;
        GraphNode currentStart = startNode;
        GraphNode currentEnd = startEdge.End;
        GraphEdge currentEdge = startEdge;

        while (true)
        {
            if (!localVisited.Add(currentEdge))
            {
                MarkVisited(localVisited, visited);
                return null;
            }

            oriented.Add(new OrientedEdge(currentEdge, currentStart, currentEnd));

            if (ReferenceEquals(currentEnd, startNode))
            {
                MarkVisited(localVisited, visited);
                return oriented;
            }

            GraphEdge? nextEdge = null;
            int candidates = 0;

            foreach (GraphEdge edge in currentEnd.Edges)
            {
                if (!edge.Active || ReferenceEquals(edge, currentEdge))
                {
                    continue;
                }

                nextEdge = edge;
                candidates++;
            }

            if (candidates != 1 || nextEdge is null)
            {
                MarkVisited(localVisited, visited);
                return null;
            }

            currentStart = currentEnd;
            currentEnd = nextEdge.Other(currentEnd);
            currentEdge = nextEdge;
        }
    }


    private static void MarkVisited(IEnumerable<GraphEdge> source, HashSet<GraphEdge> visited)
    {
        foreach (GraphEdge edge in source)
        {
            visited.Add(edge);
        }
    }


    private static bool IsOutsideCycle(IReadOnlyList<OrientedEdge> cycle, double area, GridFloodFill outsideGrid)
    {
        foreach (OrientedEdge oriented in cycle)
        {
            XYZ direction = oriented.End.Point - oriented.Start.Point;

            if (direction.IsZeroLength())
            {
                return false;
            }

            direction = direction.Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = area > 0 ? left.Negate() : left;
            XYZ middle = (oriented.Start.Point + oriented.End.Point) * 0.5;
            double offset = outsideGrid.ProbeOffset(oriented.Edge.Piece.Wall.Width * 0.5);
            XYZ probe = middle + (outward * offset);

            if (!outsideGrid.IsOutside(probe.X, probe.Y))
            {
                return false;
            }
        }

        return true;
    }


    private static double CalculateArea(IReadOnlyList<OrientedEdge> cycle)
    {
        double twiceArea = 0;

        for (int index = 0; index < cycle.Count; index++)
        {
            XYZ current = cycle[index].Start.Point;
            XYZ next = cycle[(index + 1) % cycle.Count].Start.Point;
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea * 0.5;
    }


    private static List<Line> BuildFacadeContour(ContourCycle cycle, View view, double tolerance, ILogger? logger)
    {
        List<FacadeSide> sides = BuildFacadeSides(cycle, view, logger);

        if (sides.Count != cycle.Edges.Count)
        {
            return [];
        }

        sides = MergeCollinearSides(sides, tolerance);

        if (sides.Count < 3)
        {
            return [];
        }

        var corners = new List<XYZ>(sides.Count);

        for (int index = 0; index < sides.Count; index++)
        {
            FacadeSide previous = sides[(index - 1 + sides.Count) % sides.Count];
            FacadeSide current = sides[index];

            if (!TryGetCorner(previous, current, view.Origin.Z, tolerance, out XYZ corner))
            {
                logger?.LogWarning(
                    "Контур периметра: соседние фасадные линии стен {PreviousId}/{CurrentId} не образуют угол",
                    previous.Wall.Id,
                    current.Wall.Id);
                return [];
            }

            corners.Add(corner);
        }

        var contour = new List<Line>(corners.Count);

        for (int index = 0; index < corners.Count; index++)
        {
            XYZ start = corners[index];
            XYZ end = corners[(index + 1) % corners.Count];

            if (start.DistanceTo(end) >= GeometryEpsilon)
            {
                contour.Add(Line.CreateBound(start, end));
            }
        }

        return contour.Count >= 3 ? contour : [];
    }


    private static List<FacadeSide> BuildFacadeSides(ContourCycle cycle, View view, ILogger? logger)
    {
        var sides = new List<FacadeSide>(cycle.Edges.Count);
        var faceCenters = new Dictionary<FacadeKey, XYZ>();

        foreach (OrientedEdge oriented in cycle.Edges)
        {
            AxisPiece piece = oriented.Edge.Piece;
            XYZ direction = oriented.End.Point - oriented.Start.Point;
            direction = new XYZ(direction.X, direction.Y, 0).Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = cycle.Area > 0 ? left.Negate() : left;
            int outwardSide = outward.DotProduct(piece.Perpendicular) >= 0 ? 1 : -1;
            var key = new FacadeKey(piece.Wall.Id, outwardSide);
            XYZ faceCenter;

            if (faceCenters.TryGetValue(key, out XYZ? cachedFaceCenter))
            {
                faceCenter = cachedFaceCenter;
            }
            else if (!WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
                         piece.Wall,
                         outward,
                         out _,
                         out faceCenter))
            {
                logger?.LogWarning("Контур периметра: наружная грань стены {WallId} не найдена", piece.Wall.Id);
                return [];
            }
            else
            {
                faceCenters.Add(key, faceCenter);
            }

            var origin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
            sides.Add(new FacadeSide(piece.Wall, origin, direction, oriented.Start.Point, oriented.End.Point));
        }

        return sides;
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


    private static double Cross2D(XYZ left, XYZ right) => (left.X * right.Y) - (left.Y * right.X);


    private static double DistanceToInfiniteLine(XYZ point, XYZ origin, XYZ direction) =>
        Math.Abs(Cross2D(point - origin, direction));


    private static double Distance2D(XYZ left, XYZ right)
    {
        double x = left.X - right.X;
        double y = left.Y - right.Y;
        return Math.Sqrt((x * x) + (y * y));
    }
}

using AutoDimensionModule.Core;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourBuilder
{
    private const double GeometryEpsilon = 1e-9;
    private const double AngleEpsilon = 1e-9;
    private const double IntersectionTolerance = 1e-7;

    internal sealed record GraphStats(
        int CandidateWalls,
        int ExteriorPieces,
        int DuplicateEdges,
        int BridgedGaps,
        int PrunedEdges,
        int Faces,
        int ExteriorCycles);

    internal sealed record BuildResult(List<Line> Lines, GraphStats Graph, int SelectedSides, double OffsetMm, bool IsClosed);

    private sealed record WallAxis(Wall Wall, Line Line, XYZ Direction, XYZ Perpendicular);

    private sealed record AxisPiece(Wall Wall, XYZ Start, XYZ End, XYZ Perpendicular);

    private sealed record ContourGraph(List<GraphNode> Nodes, List<GraphEdge> Edges);

    private sealed record OrientedEdge(GraphEdge Edge, GraphNode Start, GraphNode End);

    private sealed record ContourCycle(List<OrientedEdge> Edges, double Area);

    private sealed class CycleSearchState
    {
        public List<ContourCycle> Cycles { get; } = [];

        public int FaceCount { get; set; }

        public int WalkFailed { get; set; }

        public int ZeroArea { get; set; }

        public int OutsideRejected { get; set; }

        public int Duplicates { get; set; }

        public int LargestRejectedEdges { get; set; }

        public int LargestRejectedOutsideOk { get; set; }

        public int LargestRejectedOutsideFail { get; set; }

        public double LargestRejectedAbsAreaFt2 { get; set; }
    }

    private sealed record FacadeSide(Wall? Wall, XYZ Origin, XYZ Direction, XYZ GraphStart, XYZ GraphEnd);

    private sealed record FacadeKey(ElementId WallId, int OutwardSide);

    private sealed record SplitPoint(double Parameter, bool IsIntersection);

    private readonly record struct HalfEdgeKey(GraphEdge Edge, GraphNode Start);

    private sealed class GraphNode(XYZ point, int index)
    {
        public XYZ Point { get; } = point;

        /// <summary>Устойчивый идентификатор узла: ключ пары для дедупликации рёбер.</summary>
        public int Index { get; } = index;

        public List<GraphEdge> Edges { get; } = [];
    }

    private sealed class GraphEdge(AxisPiece piece, GraphNode start, GraphNode end)
    {
        public AxisPiece Piece { get; set; } = piece;

        public GraphNode Start { get; set; } = start;

        public GraphNode End { get; set; } = end;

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

            var created = new GraphNode(point, Nodes.Count);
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


    internal static BuildResult Build(IReadOnlyList<Wall> candidateWalls, IReadOnlyList<Wall> allWalls, GridFloodFill outsideGrid, View view, ILogger? logger = null)
    {
        double offsetMm = PlanDimensionThresholds.PerimeterOffsetMm;
        double offset = UnitManager.MmToFoot(offsetMm);
        List<WallAxis> allAxes = CollectAxes(allWalls);
        var candidateIds = new HashSet<ElementId>(candidateWalls.Select(static wall => wall.Id));
        List<WallAxis> candidateAxes = [.. allAxes.Where(axis => candidateIds.Contains(axis.Wall.Id))];

        if (candidateAxes.Count == 0)
        {
            logger?.LogWarning("Контур периметра: нет прямолинейных стен-кандидатов");
            return new BuildResult([], new GraphStats(0, 0, 0, 0, 0, 0, 0), 0, offsetMm, false);
        }

        List<AxisPiece> pieces = BuildExteriorPieces(candidateAxes, allAxes, outsideGrid);
        double vertexTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm);
        ContourGraph graph = BuildGraph(pieces, vertexTolerance, out int duplicateEdges);
        int degree1BeforePrune = CountDegree1Nodes(graph);
        double minDegree1GapMm = MinDegree1GapMm(graph);
        int snappedDeadEnds = SnapNearbyDegree1Nodes(graph, vertexTolerance);
        // Мост — до prune: иначе тупики по краям разрыва срезаются и сшивать нечего.
        int bridgedGaps = BridgeCollinearDeadEnds(
            graph,
            outsideGrid,
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
            vertexTolerance);
        int prunedEdges = PruneDeadEnds(graph);
        CycleSearchState cycleSearch = FindCycles(graph, outsideGrid);
        var graphStats = new GraphStats(
            candidateAxes.Count,
            pieces.Count,
            duplicateEdges,
            bridgedGaps,
            prunedEdges,
            cycleSearch.FaceCount,
            cycleSearch.Cycles.Count);

        if (cycleSearch.Cycles.Count == 0)
        {
            LogMissingExteriorCycle(
                graph,
                prunedEdges,
                pieces.Count,
                cycleSearch,
                degree1BeforePrune,
                minDegree1GapMm,
                snappedDeadEnds,
                duplicateEdges,
                bridgedGaps,
                logger);
            return new BuildResult([], graphStats, 0, offsetMm, false);
        }

        ContourCycle outerCycle = cycleSearch.Cycles[0];

        for (int index = 1; index < cycleSearch.Cycles.Count; index++)
        {
            if (Math.Abs(cycleSearch.Cycles[index].Area) > Math.Abs(outerCycle.Area))
            {
                outerCycle = cycleSearch.Cycles[index];
            }
        }

        List<Line> facadeContour = BuildFacadeContour(outerCycle, view, vertexTolerance, offset: 0, logger);

        if (facadeContour.Count == 0)
        {
            return new BuildResult([], graphStats, 0, offsetMm, false);
        }

        if (!IsClosed(facadeContour, vertexTolerance))
        {
            logger?.LogWarning("Контур периметра: фасадный контур не замкнут, сторон={Sides}", facadeContour.Count);
            return new BuildResult([], graphStats, facadeContour.Count, offsetMm, false);
        }

        if (!HasOutsideMajority(facadeContour, outsideGrid))
        {
            logger?.LogWarning("Контур периметра: фасадный контур отклонён grid-проверкой Outside");
            return new BuildResult([], graphStats, facadeContour.Count, offsetMm, false);
        }

        List<Line> offsetContour = OffsetClosedContour(facadeContour, offset, view, vertexTolerance, logger);

        if (offsetContour.Count == 0)
        {
            logger?.LogWarning(
                "Контур периметра: offset {OffsetMm:F0} мм не построен, рисуем фасадный контур без отступа",
                offsetMm);
            return new BuildResult(facadeContour, graphStats, facadeContour.Count, 0, true);
        }

        bool isClosed = IsClosed(offsetContour, vertexTolerance);
        bool isOutside = IsOutside(offsetContour, outsideGrid);
        bool hasSelfIntersection = HasSelfIntersection(offsetContour);

        if (!isClosed || !isOutside || hasSelfIntersection)
        {
            logger?.LogWarning(
                "Контур периметра: offset {OffsetMm:F0} мм отклонён (замкнут={Closed}, снаружи={Outside}, самопересечение={SelfIntersection}), рисуем фасадный контур без отступа",
                offsetMm,
                isClosed,
                isOutside,
                hasSelfIntersection);
            return new BuildResult(facadeContour, graphStats, facadeContour.Count, 0, true);
        }

        return new BuildResult(offsetContour, graphStats, offsetContour.Count, offsetMm, true);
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
            List<SplitPoint> splitPoints = BuildSplitPoints(axis, allAxes, outsideGrid);
            double? runStart = null;
            double runEnd = 0;

            for (int index = 0; index < splitPoints.Count - 1; index++)
            {
                double startParameter = splitPoints[index].Parameter;
                double endParameter = splitPoints[index + 1].Parameter;

                if (endParameter - startParameter < GeometryEpsilon)
                {
                    continue;
                }

                if (!IsMicroPieceExterior(axis, startParameter, endParameter, outsideGrid))
                {
                    if (runStart is not null)
                    {
                        pieces.Add(CreateAxisPiece(axis, runStart.Value, runEnd));
                        runStart = null;
                    }

                    continue;
                }

                // Пересечение — узел графа: не сливать наружные куски через него.
                if (runStart is not null && splitPoints[index].IsIntersection)
                {
                    pieces.Add(CreateAxisPiece(axis, runStart.Value, startParameter));
                    runStart = startParameter;
                    runEnd = endParameter;
                    continue;
                }

                runStart ??= startParameter;
                runEnd = endParameter;
            }

            if (runStart is not null)
            {
                pieces.Add(CreateAxisPiece(axis, runStart.Value, runEnd));
            }
        }

        return pieces;
    }


    private static bool IsMicroPieceExterior(WallAxis axis, double startParameter, double endParameter, GridFloodFill outsideGrid)
    {
        double middleParameter = (startParameter + endParameter) * 0.5;
        XYZ middle = axis.Line.Evaluate(middleParameter, true);
        double probeOffset = outsideGrid.ProbeOffset(axis.Wall.Width * 0.5);
        XYZ plusProbe = middle + (axis.Perpendicular * probeOffset);
        XYZ minusProbe = middle - (axis.Perpendicular * probeOffset);
        return outsideGrid.IsOutside(plusProbe.X, plusProbe.Y)
            || outsideGrid.IsOutside(minusProbe.X, minusProbe.Y);
    }


    private static AxisPiece CreateAxisPiece(WallAxis axis, double startParameter, double endParameter) =>
        new(
            axis.Wall,
            axis.Line.Evaluate(startParameter, true),
            axis.Line.Evaluate(endParameter, true),
            axis.Perpendicular);


    private static List<SplitPoint> BuildSplitPoints(WallAxis axis, IReadOnlyList<WallAxis> allAxes, GridFloodFill outsideGrid)
    {
        var points = new List<SplitPoint> { new(0, false), new(1, false) };
        int gridSegments = Math.Max(1, (int)Math.Ceiling(axis.Line.Length / outsideGrid.CellSize));

        for (int index = 1; index < gridSegments; index++)
        {
            points.Add(new SplitPoint(index / (double)gridSegments, false));
        }

        foreach (WallAxis other in allAxes)
        {
            if (other.Wall.Id == axis.Wall.Id)
            {
                continue;
            }

            AddIntersectionParameters(axis, other, points);
        }

        points.Sort(static (left, right) => left.Parameter.CompareTo(right.Parameter));
        var unique = new List<SplitPoint>(points.Count);

        foreach (SplitPoint point in points)
        {
            double clamped = Math.Max(0, Math.Min(1, point.Parameter));

            if (unique.Count == 0 || clamped - unique[^1].Parameter > GeometryEpsilon)
            {
                unique.Add(new SplitPoint(clamped, point.IsIntersection));
            }
            else if (point.IsIntersection)
            {
                unique[^1] = new SplitPoint(unique[^1].Parameter, true);
            }
        }

        return unique;
    }


    private static void AddIntersectionParameters(WallAxis axis, WallAxis other, List<SplitPoint> points)
    {
        XYZ start = axis.Line.GetEndPoint(0);
        XYZ otherStart = other.Line.GetEndPoint(0);
        XYZ axisVector = axis.Line.GetEndPoint(1) - start;
        XYZ otherVector = other.Line.GetEndPoint(1) - otherStart;
        double denominator = Cross2D(axisVector, otherVector);
        double tolerance = UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            if (DistanceToInfiniteLine(otherStart, start, axis.Direction) > tolerance)
            {
                return;
            }

            AddProjectedParameter(axis, other.Line.GetEndPoint(0), points, tolerance);
            AddProjectedParameter(axis, other.Line.GetEndPoint(1), points, tolerance);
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
            points.Add(new SplitPoint(axisParameter, true));
        }
    }


    private static void AddProjectedParameter(WallAxis axis, XYZ point, List<SplitPoint> points, double tolerance)
    {
        XYZ start = axis.Line.GetEndPoint(0);
        double projection = (point - start).DotProduct(axis.Direction);
        double parameter = projection / axis.Line.Length;
        double parameterTolerance = tolerance / axis.Line.Length;

        if (parameter >= -parameterTolerance && parameter <= 1 + parameterTolerance)
        {
            points.Add(new SplitPoint(parameter, true));
        }
    }


    // Несколько стен на одной оси (слои, парапет, стены-сегменты) дают несколько AxisPiece на один
    // и тот же участок кольца. Два прямых ребра между одной парой узлов — это одно и то же ребро,
    // и оставлять оба нельзя по двум причинам: они образуют вырожденную 2-угольную грань нулевой
    // площади, а в обходе граней два входящих полуребра получают в FindNextFaceEdge (углы совпадают,
    // тай-брейк по ElementId несимметричен) одного и того же преемника — next перестаёт быть
    // перестановкой, и обход внешнего кольца обрывается, не вернувшись в старт.
    private static ContourGraph BuildGraph(IReadOnlyList<AxisPiece> pieces, double tolerance, out int duplicates)
    {
        var nodeIndex = new NodeIndex(tolerance);
        var edges = new List<GraphEdge>(pieces.Count);
        var byNodePair = new Dictionary<(int Low, int High), GraphEdge>(pieces.Count);
        duplicates = 0;

        foreach (AxisPiece piece in pieces)
        {
            GraphNode start = nodeIndex.GetOrCreate(piece.Start);
            GraphNode end = nodeIndex.GetOrCreate(piece.End);

            if (ReferenceEquals(start, end))
            {
                continue;
            }

            (int Low, int High) key = start.Index < end.Index
                ? (start.Index, end.Index)
                : (end.Index, start.Index);

            if (byNodePair.TryGetValue(key, out GraphEdge? existing))
            {
                duplicates++;

                // Фасадная линия стороны берётся по наружной грани этой стены — держим самую
                // толстую: у тонкой стены-дубля грань уходит внутрь на разницу толщин, а это уже
                // сравнимо с ContourVertexMergeMm и рвёт слияние коллинеарных сторон.
                if (piece.Wall.Width > existing.Piece.Wall.Width)
                {
                    existing.Piece = OrientPiece(piece, existing.Start.Point);
                }

                continue;
            }

            var edge = new GraphEdge(piece, start, end);
            start.Edges.Add(edge);
            end.Edges.Add(edge);
            edges.Add(edge);
            byNodePair.Add(key, edge);
        }

        return new ContourGraph(nodeIndex.Nodes, edges);
    }


    /// <summary>Разворачивает кусок оси так, чтобы его начало отвечало началу ребра: направление куска задаёт обход граней.</summary>
    private static AxisPiece OrientPiece(AxisPiece piece, XYZ edgeStart) =>
        Distance2D(piece.Start, edgeStart) <= Distance2D(piece.End, edgeStart)
            ? piece
            : new AxisPiece(piece.Wall, piece.End, piece.Start, piece.Perpendicular.Negate());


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


    private static int CountDegree1Nodes(ContourGraph graph)
    {
        int count = 0;

        foreach (GraphNode node in graph.Nodes)
        {
            if (ActiveDegree(node) == 1)
            {
                count++;
            }
        }

        return count;
    }


    private static double MinDegree1GapMm(ContourGraph graph)
    {
        var deadEnds = new List<GraphNode>();

        foreach (GraphNode node in graph.Nodes)
        {
            if (ActiveDegree(node) == 1)
            {
                deadEnds.Add(node);
            }
        }

        if (deadEnds.Count < 2)
        {
            return double.PositiveInfinity;
        }

        double minGap = double.PositiveInfinity;

        for (int left = 0; left < deadEnds.Count; left++)
        {
            for (int right = left + 1; right < deadEnds.Count; right++)
            {
                if (!CanSnapDegree1Pair(deadEnds[left], deadEnds[right]))
                {
                    continue;
                }

                double gap = Distance2D(deadEnds[left].Point, deadEnds[right].Point);

                if (gap < minGap)
                {
                    minGap = gap;
                }
            }
        }

        return double.IsPositiveInfinity(minGap) ? minGap : UnitManager.FootToMm(minGap);
    }


    private static int SnapNearbyDegree1Nodes(ContourGraph graph, double snapDistance)
    {
        int snapped = 0;

        while (true)
        {
            GraphNode? left = null;
            GraphNode? right = null;
            double bestGap = snapDistance;

            var deadEnds = new List<GraphNode>();

            foreach (GraphNode node in graph.Nodes)
            {
                if (ActiveDegree(node) == 1)
                {
                    deadEnds.Add(node);
                }
            }

            for (int i = 0; i < deadEnds.Count; i++)
            {
                for (int j = i + 1; j < deadEnds.Count; j++)
                {
                    if (!CanSnapDegree1Pair(deadEnds[i], deadEnds[j]))
                    {
                        continue;
                    }

                    double gap = Distance2D(deadEnds[i].Point, deadEnds[j].Point);

                    if (gap <= bestGap)
                    {
                        bestGap = gap;
                        left = deadEnds[i];
                        right = deadEnds[j];
                    }
                }
            }

            if (left is null || right is null)
            {
                return snapped;
            }

            MergeNodes(graph, left, right);
            snapped++;
        }
    }


    /// <summary>
    /// Сшивает разрыв в прямом участке кольца ребром-мостом. Разрыв даёт периметральный элемент без
    /// прямой оси (витраж, криволинейная стена, колонна): в графе остаётся пара тупиков на одной
    /// прямой, смотрящих друг на друга, и внешнего цикла не существует. Слить их как
    /// <see cref="SnapNearbyDegree1Nodes"/> нельзя — зазор метровый, узлы уехали бы вместе с
    /// контуром. Стена моста берётся у более длинного соседа: фасадная линия моста совпадает
    /// с соседней и схлопывается в <see cref="MergeCollinearSides"/>, поэтому в контур мост
    /// собственной стороной не входит. Косые разрывы (мост не коллинеарен обоим тупикам) не
    /// сшиваются: там донорская грань перпендикулярна мосту и дала бы ложный угол.
    /// </summary>
    private static int BridgeCollinearDeadEnds(ContourGraph graph, GridFloodFill outsideGrid, double maxGap, double tolerance)
    {
        int bridged = 0;

        while (true)
        {
            var deadEnds = new List<GraphNode>();

            foreach (GraphNode node in graph.Nodes)
            {
                if (ActiveDegree(node) == 1)
                {
                    deadEnds.Add(node);
                }
            }

            GraphNode? left = null;
            GraphNode? right = null;
            double bestGap = maxGap;

            for (int i = 0; i < deadEnds.Count; i++)
            {
                for (int j = i + 1; j < deadEnds.Count; j++)
                {
                    double gap = Distance2D(deadEnds[i].Point, deadEnds[j].Point);

                    if (gap > bestGap
                        || !CanBridgeDeadEndPair(graph, deadEnds[i], deadEnds[j], outsideGrid, tolerance))
                    {
                        continue;
                    }

                    bestGap = gap;
                    left = deadEnds[i];
                    right = deadEnds[j];
                }
            }

            if (left is null || right is null)
            {
                return bridged;
            }

            AddBridgeEdge(graph, left, right);
            bridged++;
        }
    }


    private static bool CanBridgeDeadEndPair(ContourGraph graph, GraphNode left, GraphNode right, GridFloodFill outsideGrid, double tolerance)
    {
        if (!CanSnapDegree1Pair(left, right))
        {
            return false;
        }

        GraphEdge leftEdge = GetSingleActiveEdge(left)!;
        GraphEdge rightEdge = GetSingleActiveEdge(right)!;
        XYZ leftInward = GetOutgoingDirection(leftEdge, left);
        XYZ rightInward = GetOutgoingDirection(rightEdge, right);
        XYZ gap = right.Point - left.Point;
        XYZ bridge = new XYZ(gap.X, gap.Y, 0);

        if (bridge.IsZeroLength())
        {
            return false;
        }

        bridge = bridge.Normalize();

        // Тупики смотрят друг на друга (рёбра уходят от разрыва) и лежат на одной прямой:
        // отклонение поперёк оси соседа не больше допуска слияния вершин.
        bool isCollinearGap = leftInward.DotProduct(bridge) < 0
            && rightInward.DotProduct(bridge) > 0
            && DistanceToInfiniteLine(right.Point, left.Point, leftInward) <= tolerance
            && DistanceToInfiniteLine(left.Point, right.Point, rightInward) <= tolerance;

        return isCollinearGap
            && !HasBridgeIntersection(graph, left, right, tolerance)
            && HasConsistentOutsideSide(left, right, outsideGrid);
    }


    private static bool HasBridgeIntersection(ContourGraph graph, GraphNode left, GraphNode right, double tolerance)
    {
        Line bridge = Line.CreateBound(left.Point, right.Point);

        foreach (GraphEdge edge in graph.Edges)
        {
            if (!edge.Active
                || ReferenceEquals(edge.Start, left)
                || ReferenceEquals(edge.End, left)
                || ReferenceEquals(edge.Start, right)
                || ReferenceEquals(edge.End, right))
            {
                continue;
            }

            Line existing = Line.CreateBound(edge.Start.Point, edge.End.Point);

            if (SegmentsIntersect2D(bridge, existing, tolerance))
            {
                return true;
            }
        }

        return false;
    }


    private static bool HasConsistentOutsideSide(GraphNode left, GraphNode right, GridFloodFill outsideGrid)
    {
        GraphEdge donor = GetBridgeDonor(left, right);
        XYZ gap = right.Point - left.Point;
        XYZ direction = new XYZ(gap.X, gap.Y, 0).Normalize();
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction).Normalize();
        double offset = outsideGrid.ProbeOffset(donor.Piece.Wall.Width * 0.5);
        int samples = Math.Max(1, (int)Math.Ceiling(gap.GetLength() / outsideGrid.CellSize));
        int plusOutside = 0;
        int minusOutside = 0;

        for (int index = 0; index < samples; index++)
        {
            XYZ point = left.Point + (gap * ((index + 0.5) / samples));
            XYZ plus = point + (perpendicular * offset);
            XYZ minus = point - (perpendicular * offset);

            if (outsideGrid.IsOutside(plus.X, plus.Y))
            {
                plusOutside++;
            }

            if (outsideGrid.IsOutside(minus.X, minus.Y))
            {
                minusOutside++;
            }
        }

        return (plusOutside == samples && minusOutside == 0)
            || (minusOutside == samples && plusOutside == 0);
    }


    private static GraphEdge GetBridgeDonor(GraphNode left, GraphNode right)
    {
        GraphEdge leftEdge = GetSingleActiveEdge(left)!;
        GraphEdge rightEdge = GetSingleActiveEdge(right)!;
        return Distance2D(leftEdge.Start.Point, leftEdge.End.Point)
            >= Distance2D(rightEdge.Start.Point, rightEdge.End.Point)
            ? leftEdge
            : rightEdge;
    }


    private static void AddBridgeEdge(ContourGraph graph, GraphNode left, GraphNode right)
    {
        GraphEdge donor = GetBridgeDonor(left, right);

        XYZ direction = new XYZ(right.Point.X - left.Point.X, right.Point.Y - left.Point.Y, 0).Normalize();
        var piece = new AxisPiece(
            donor.Piece.Wall,
            left.Point,
            right.Point,
            XYZ.BasisZ.CrossProduct(direction).Normalize());

        var edge = new GraphEdge(piece, left, right);
        left.Edges.Add(edge);
        right.Edges.Add(edge);
        graph.Edges.Add(edge);
    }


    private static bool CanSnapDegree1Pair(GraphNode left, GraphNode right)
    {
        GraphEdge? leftEdge = GetSingleActiveEdge(left);
        GraphEdge? rightEdge = GetSingleActiveEdge(right);
        return leftEdge is not null
            && rightEdge is not null
            && !ReferenceEquals(leftEdge, rightEdge);
    }


    private static GraphEdge? GetSingleActiveEdge(GraphNode node)
    {
        GraphEdge? found = null;

        foreach (GraphEdge edge in node.Edges)
        {
            if (!edge.Active)
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = edge;
        }

        return found;
    }


    private static void MergeNodes(ContourGraph graph, GraphNode keep, GraphNode remove)
    {
        if (ReferenceEquals(keep, remove))
        {
            return;
        }

        List<GraphEdge> edges = [.. remove.Edges];

        foreach (GraphEdge edge in edges)
        {
            if (ReferenceEquals(edge.Start, remove))
            {
                edge.Start = keep;
            }
            else if (ReferenceEquals(edge.End, remove))
            {
                edge.End = keep;
            }

            remove.Edges.Remove(edge);

            if (!keep.Edges.Contains(edge))
            {
                keep.Edges.Add(edge);
            }

            if (ReferenceEquals(edge.Start, edge.End))
            {
                edge.Active = false;
            }
        }

        graph.Nodes.Remove(remove);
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


    private static CycleSearchState FindCycles(ContourGraph graph, GridFloodFill outsideGrid)
    {
        var state = new CycleSearchState();
        var visited = new HashSet<HalfEdgeKey>();

        foreach (GraphEdge edge in graph.Edges)
        {
            if (!edge.Active)
            {
                continue;
            }

            TryAddFace(edge, edge.Start, outsideGrid, visited, state);
            TryAddFace(edge, edge.End, outsideGrid, visited, state);
        }

        return state;
    }


    private static void TryAddFace(
        GraphEdge edge,
        GraphNode start,
        GridFloodFill outsideGrid,
        HashSet<HalfEdgeKey> visited,
        CycleSearchState state)
    {
        var startKey = new HalfEdgeKey(edge, start);

        if (visited.Contains(startKey))
        {
            return;
        }

        List<OrientedEdge>? oriented = TryWalkFace(edge, start, visited);

        if (oriented is null)
        {
            state.WalkFailed++;
            return;
        }

        state.FaceCount++;
        double area = CalculateArea(oriented);
        double absArea = Math.Abs(area);

        if (absArea <= GeometryEpsilon)
        {
            state.ZeroArea++;
            return;
        }

        (bool isOutside, int outsideOk, int outsideFail) = EvaluateOutsideCycle(oriented, area, outsideGrid);

        if (!isOutside)
        {
            state.OutsideRejected++;

            if (absArea > state.LargestRejectedAbsAreaFt2)
            {
                state.LargestRejectedAbsAreaFt2 = absArea;
                state.LargestRejectedEdges = oriented.Count;
                state.LargestRejectedOutsideOk = outsideOk;
                state.LargestRejectedOutsideFail = outsideFail;
            }

            return;
        }

        if (ContainsEquivalentCycle(state.Cycles, oriented))
        {
            state.Duplicates++;
            return;
        }

        state.Cycles.Add(new ContourCycle(oriented, area));
    }


    private static void LogMissingExteriorCycle(
        ContourGraph graph,
        int prunedEdges,
        int exteriorPieces,
        CycleSearchState state,
        int degree1BeforePrune,
        double minDegree1GapMm,
        int snappedDeadEnds,
        int duplicateEdges,
        int bridgedGaps,
        ILogger? logger)
    {
        int activeEdges = 0;
        int activeNodes = 0;

        foreach (GraphEdge edge in graph.Edges)
        {
            if (edge.Active)
            {
                activeEdges++;
            }
        }

        foreach (GraphNode node in graph.Nodes)
        {
            if (ActiveDegree(node) > 0)
            {
                activeNodes++;
            }
        }

        logger?.LogWarning(
            "Контур периметра: внешний замкнутый цикл не найден — частей={Pieces}, дублейОсей={DuplicateEdges}, мостов={Bridged}, тупиков={Pruned}, рёбер={ActiveEdges}, узлов={ActiveNodes}, deg1доPrune={Degree1}, minЗазорDeg1={MinGapMm:F0} мм, схлопнутоУглов={Snapped}, граней={Faces}, обходСбой={WalkFailed}, нулеваяПлощадь={ZeroArea}, внеОтклонено={OutsideRejected}, дубли={Duplicates}; крупнейшая отклонённая: сторон={RejectedEdges}, площадь={RejectedAreaM2:F1} м², пробOutside={OutsideOk}/{OutsideTotal}",
            exteriorPieces,
            duplicateEdges,
            bridgedGaps,
            prunedEdges,
            activeEdges,
            activeNodes,
            degree1BeforePrune,
            double.IsPositiveInfinity(minDegree1GapMm) ? -1 : minDegree1GapMm,
            snappedDeadEnds,
            state.FaceCount,
            state.WalkFailed,
            state.ZeroArea,
            state.OutsideRejected,
            state.Duplicates,
            state.LargestRejectedEdges,
            state.LargestRejectedAbsAreaFt2 * 0.09290304,
            state.LargestRejectedOutsideOk,
            state.LargestRejectedOutsideOk + state.LargestRejectedOutsideFail);
    }


    private static bool ContainsEquivalentCycle(IReadOnlyList<ContourCycle> cycles, IReadOnlyList<OrientedEdge> candidate)
    {
        var candidateEdges = new HashSet<GraphEdge>();

        foreach (OrientedEdge oriented in candidate)
        {
            candidateEdges.Add(oriented.Edge);
        }

        foreach (ContourCycle cycle in cycles)
        {
            if (cycle.Edges.Count != candidateEdges.Count)
            {
                continue;
            }

            bool equivalent = true;

            foreach (OrientedEdge oriented in cycle.Edges)
            {
                if (!candidateEdges.Contains(oriented.Edge))
                {
                    equivalent = false;
                    break;
                }
            }

            if (equivalent)
            {
                return true;
            }
        }

        return false;
    }


    private static List<OrientedEdge>? TryWalkFace(GraphEdge startEdge, GraphNode startNode, HashSet<HalfEdgeKey> visited)
    {
        var localVisited = new HashSet<HalfEdgeKey>();
        var oriented = new List<OrientedEdge>();
        var startKey = new HalfEdgeKey(startEdge, startNode);
        GraphNode currentStart = startNode;
        GraphNode currentEnd = startEdge.Other(startNode);
        GraphEdge currentEdge = startEdge;

        while (true)
        {
            var currentKey = new HalfEdgeKey(currentEdge, currentStart);

            if (!localVisited.Add(currentKey))
            {
                if (!currentKey.Equals(startKey))
                {
                    return null;
                }

                MarkVisited(localVisited, visited);
                return oriented;
            }

            oriented.Add(new OrientedEdge(currentEdge, currentStart, currentEnd));
            GraphEdge? nextEdge = FindNextFaceEdge(currentEnd, currentEdge);

            if (nextEdge is null)
            {
                return null;
            }

            currentStart = currentEnd;
            currentEnd = nextEdge.Other(currentEnd);
            currentEdge = nextEdge;
        }
    }


    private static GraphEdge? FindNextFaceEdge(GraphNode current, GraphEdge incoming)
    {
        XYZ reverse = GetOutgoingDirection(incoming, current);
        double reverseAngle = Math.Atan2(reverse.Y, reverse.X);
        GraphEdge? selected = null;
        double smallestClockwiseTurn = double.MaxValue;
        double selectedOutgoingAngle = 0;

        foreach (GraphEdge candidate in current.Edges)
        {
            if (!candidate.Active || ReferenceEquals(candidate, incoming))
            {
                continue;
            }

            XYZ direction = GetOutgoingDirection(candidate, current);
            double angle = Math.Atan2(direction.Y, direction.X);
            double clockwiseTurn = NormalizeAngle(reverseAngle - angle);

            if (clockwiseTurn < smallestClockwiseTurn - AngleEpsilon)
            {
                selected = candidate;
                smallestClockwiseTurn = clockwiseTurn;
                selectedOutgoingAngle = angle;
            }
            else if (Math.Abs(clockwiseTurn - smallestClockwiseTurn) <= AngleEpsilon
                     && IsPreferredFaceCandidate(candidate, angle, selected, selectedOutgoingAngle))
            {
                selected = candidate;
                selectedOutgoingAngle = angle;
            }
        }

        return selected;
    }


    private static bool IsPreferredFaceCandidate(
        GraphEdge candidate,
        double candidateAngle,
        GraphEdge? current,
        double currentAngle)
    {
        if (current is null)
        {
            return true;
        }

        if (candidateAngle < currentAngle - AngleEpsilon)
        {
            return true;
        }

        if (candidateAngle > currentAngle + AngleEpsilon)
        {
            return false;
        }

        return GetRawElementId(candidate.Piece.Wall.Id) < GetRawElementId(current.Piece.Wall.Id);
    }


    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif


    private static double NormalizeAngle(double angle)
    {
        double fullTurn = Math.PI * 2;
        double normalized = angle % fullTurn;
        return normalized < 0 ? normalized + fullTurn : normalized;
    }


    private static void MarkVisited(IEnumerable<HalfEdgeKey> source, HashSet<HalfEdgeKey> visited)
    {
        foreach (HalfEdgeKey edge in source)
        {
            visited.Add(edge);
        }
    }


    private static (bool IsOutside, int OutsideOk, int OutsideFail) EvaluateOutsideCycle(
        IReadOnlyList<OrientedEdge> cycle,
        double area,
        GridFloodFill outsideGrid)
    {
        int outsideOk = 0;
        int outsideFail = 0;
        double outsideLength = 0;
        double insideLength = 0;

        foreach (OrientedEdge oriented in cycle)
        {
            XYZ direction = GetOutgoingDirection(oriented.Edge, oriented.Start);
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = area > 0 ? left.Negate() : left;
            XYZ segment = oriented.End.Point - oriented.Start.Point;
            double offset = outsideGrid.ProbeOffset(oriented.Edge.Piece.Wall.Width * 0.5);
            int samples = Math.Max(1, (int)Math.Ceiling(segment.GetLength() / outsideGrid.CellSize));
            double sampleLength = segment.GetLength() / samples;

            for (int index = 0; index < samples; index++)
            {
                XYZ point = oriented.Start.Point + (segment * ((index + 0.5) / samples));
                XYZ probe = point + (outward * offset);

                if (outsideGrid.IsOutside(probe.X, probe.Y))
                {
                    outsideOk++;
                    outsideLength += sampleLength;
                }
                else
                {
                    outsideFail++;
                    insideLength += sampleLength;
                }
            }
        }

        return (outsideLength > insideLength, outsideOk, outsideFail);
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


    private static List<Line> BuildFacadeContour(ContourCycle cycle, View view, double tolerance, double offset, ILogger? logger)
    {
        List<FacadeSide> sides = BuildFacadeSides(cycle, view, offset, logger);

        if (sides.Count != cycle.Edges.Count)
        {
            return [];
        }

        sides = MergeCollinearSides(sides, tolerance);

        if (sides.Count < 3)
        {
            logger?.LogWarning("Контур периметра: после объединения осталось сторон={Sides}", sides.Count);
            return [];
        }

        return BuildContourFromFacadeSides(sides, view, tolerance, logger);
    }


    private static List<Line> OffsetClosedContour(
        IReadOnlyList<Line> contour,
        double offset,
        View view,
        double tolerance,
        ILogger? logger)
    {
        if (contour.Count < 3 || offset <= GeometryEpsilon)
        {
            return [.. contour];
        }

        double area = CalculateContourArea(contour);
        var sides = new List<FacadeSide>(contour.Count);

        for (int index = 0; index < contour.Count; index++)
        {
            Line line = contour[index];
            XYZ direction = new XYZ(line.Direction.X, line.Direction.Y, 0);

            if (direction.IsZeroLength())
            {
                logger?.LogWarning("Контур периметра: вырожденная фасадная сторона при offset, индекс={Index}", index);
                return [];
            }

            direction = direction.Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = area > 0 ? left.Negate() : left;
            XYZ start = line.GetEndPoint(0);
            XYZ origin = new XYZ(start.X, start.Y, view.Origin.Z) + (outward * offset);
            sides.Add(new FacadeSide(
                null,
                origin,
                direction,
                start,
                line.GetEndPoint(1)));
        }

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


    private static List<FacadeSide> BuildFacadeSides(ContourCycle cycle, View view, double offset, ILogger? logger)
    {
        var sides = new List<FacadeSide>(cycle.Edges.Count);
        var faceCenters = new Dictionary<FacadeKey, XYZ>();

        foreach (OrientedEdge oriented in cycle.Edges)
        {
            AxisPiece piece = oriented.Edge.Piece;
            XYZ direction = GetOutgoingDirection(oriented.Edge, oriented.Start);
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

            var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
            XYZ origin = facadeOrigin + (outward * offset);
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


    private static bool IsOutside(IReadOnlyList<Line> contour, GridFloodFill outsideGrid)
    {
        foreach (Line line in contour)
        {
            if (!outsideGrid.IsOutsideSegment(line.GetEndPoint(0), line.GetEndPoint(1)))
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


    private static XYZ GetOutgoingDirection(GraphEdge edge, GraphNode start)
    {
        XYZ direction = edge.Piece.End - edge.Piece.Start;
        direction = new XYZ(direction.X, direction.Y, 0).Normalize();
        return ReferenceEquals(start, edge.Start) ? direction : direction.Negate();
    }


    private static double DistanceToInfiniteLine(XYZ point, XYZ origin, XYZ direction) =>
        Math.Abs(Cross2D(point - origin, direction));


    private static double Distance2D(XYZ left, XYZ right)
    {
        double x = left.X - right.X;
        double y = left.Y - right.Y;
        return Math.Sqrt((x * x) + (y * y));
    }
}

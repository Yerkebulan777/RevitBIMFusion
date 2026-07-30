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

    private sealed record FacadeSide(Wall? Wall, XYZ Origin, XYZ Direction, XYZ GraphStart, XYZ GraphEnd);

    private sealed record FacadeKey(ElementId WallId, int OutwardSide);

    private sealed record SplitPoint(double Parameter, bool IsIntersection);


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
        List<TopologySegment> topologySegments = [.. pieces.Select(ToTopologySegment)];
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
        var graphStats = new GraphStats(
            candidateAxes.Count,
            pieces.Count,
            topologyStats.DuplicateEdges,
            topologyStats.BridgedGaps,
            topologyStats.PrunedEdges,
            topologyStats.Faces,
            topologyStats.ExteriorCycles);

        if (topology.ExteriorCycle is null)
        {
            LogMissingExteriorCycle(
                topologyStats,
                pieces.Count,
                logger);
            return new BuildResult([], graphStats, 0, offsetMm, false);
        }

        Dictionary<long, Wall> wallsById = candidateWalls.ToDictionary(wall => GetRawElementId(wall.Id));
        List<Line> facadeContour = BuildFacadeContour(topology.ExteriorCycle, wallsById, view, vertexTolerance, offset: 0, logger);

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


    private static TopologySegment ToTopologySegment(AxisPiece piece) =>
        new(
            GetRawElementId(piece.Wall.Id),
            new TopologyPoint(piece.Start.X, piece.Start.Y),
            new TopologyPoint(piece.End.X, piece.End.Y),
            new TopologyPoint(piece.Perpendicular.X, piece.Perpendicular.Y),
            piece.Wall.Width * 0.5);


    private static XYZ ToXyz(TopologyPoint point) => new(point.X, point.Y, 0);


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

    private static void LogMissingExteriorCycle(TopologyStats stats, int exteriorPieces, ILogger? logger)
    {
        logger?.LogWarning(
            "Контур периметра: внешний замкнутый цикл не найден — частей={Pieces}, дублейОсей={DuplicateEdges}, мостов={Bridged}, тупиков={Pruned}, deg1доPrune={Degree1}, minЗазорDeg1={MinGapMm:F0} мм, схлопнутоУглов={Snapped}, граней={Faces}, обходСбой={WalkFailed}, нулеваяПлощадь={ZeroArea}, внеОтклонено={OutsideRejected}, дубли={Duplicates}; крупнейшая отклонённая: сторон={RejectedEdges}, площадь={RejectedAreaM2:F1} м², пробOutside={OutsideOk}/{OutsideTotal}",
            exteriorPieces,
            stats.DuplicateEdges,
            stats.BridgedGaps,
            stats.PrunedEdges,
            stats.Degree1BeforePrune,
            double.IsPositiveInfinity(stats.MinDegree1Gap) ? -1 : UnitManager.FootToMm(stats.MinDegree1Gap),
            stats.SnappedDeadEnds,
            stats.Faces,
            stats.WalkFailed,
            stats.ZeroArea,
            stats.OutsideRejected,
            stats.DuplicateCycles,
            stats.LargestRejectedEdges,
            stats.LargestRejectedAbsArea * 0.09290304,
            stats.LargestRejectedOutsideOk,
            stats.LargestRejectedOutsideOk + stats.LargestRejectedOutsideFail);
    }


    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif




    private static List<Line> BuildFacadeContour(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, double tolerance, double offset, ILogger? logger)
    {
        List<FacadeSide> sides = BuildFacadeSides(cycle, wallsById, view, offset, logger);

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


    private static List<FacadeSide> BuildFacadeSides(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, double offset, ILogger? logger)
    {
        var sides = new List<FacadeSide>(cycle.Edges.Count);
        var faceCenters = new Dictionary<FacadeKey, XYZ>();

        foreach (TopologyOrientedEdge oriented in cycle.Edges)
        {
            if (!wallsById.TryGetValue(oriented.Segment.SourceId, out Wall? wall))
            {
                logger?.LogWarning("Контур периметра: стена {WallId} для topology-рёбер не найдена", oriented.Segment.SourceId);
                return [];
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
                logger?.LogWarning("Контур периметра: наружная грань стены {WallId} не найдена", wall.Id);
                return [];
            }
            else
            {
                faceCenters.Add(key, faceCenter);
            }

            var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
            XYZ origin = facadeOrigin + (outward * offset);
            sides.Add(new FacadeSide(wall, origin, direction, ToXyz(oriented.Start), ToXyz(oriented.End)));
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


    private static double DistanceToInfiniteLine(XYZ point, XYZ origin, XYZ direction) =>
        Math.Abs(Cross2D(point - origin, direction));


    private static double Distance2D(XYZ left, XYZ right)
    {
        double x = left.X - right.X;
        double y = left.Y - right.Y;
        return Math.Sqrt((x * x) + (y * y));
    }
}

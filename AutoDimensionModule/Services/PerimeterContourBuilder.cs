using AutoDimensionModule.Core;
using AutoDimensionTopology;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourBuilder
{
    internal sealed record GraphStats(TopologyStats Topology, int FacadeAxisFallbacks);

    internal enum ContourGeometry
    {
        None,
        Facade,
        Axis
    }

    internal sealed record BuildResult(List<Line> Lines, GraphStats Graph, int SelectedSides, ContourGeometry Geometry);

    private sealed record FacadeKey(ElementId WallId, int OutwardSide);

    internal static BuildResult Build(PerimeterFindResult perimeter, IReadOnlyList<Wall> allWalls, View view, ILogger? logger = null)
    {
        TopologyBuildResult? topology = perimeter.Topology;

        if (topology?.ExteriorCycle is null)
        {
            TopologyStats stats = topology?.Stats ?? TopologyStats.Empty;
            LogMissingExteriorCycle(stats, logger);
            return new BuildResult(
                [],
                new GraphStats(stats, 0),
                0,
                ContourGeometry.None);
        }

        double vertexTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm);
        Dictionary<long, Wall> wallsById = allWalls.ToDictionary(wall => GetRawElementId(wall.Id));
        (List<Line> facadeContour, int axisFallbacks) = BuildFacadeContour(
            topology.ExteriorCycle,
            wallsById,
            view,
            vertexTolerance,
            logger);
        var graphStats = new GraphStats(topology.Stats, axisFallbacks);

        if (facadeContour.Count > 0)
        {
            return new BuildResult(facadeContour, graphStats, facadeContour.Count, ContourGeometry.Facade);
        }

        List<Line> axisContour = BuildAxisContour(topology.ExteriorCycle, view, vertexTolerance, logger);

        if (axisContour.Count > 0)
        {
            logger?.LogWarning("Контур периметра: фасад не собран, рисуется замкнутый осевой цикл");
            return new BuildResult(axisContour, graphStats, axisContour.Count, ContourGeometry.Axis);
        }

        return new BuildResult([], graphStats, 0, ContourGeometry.None);
    }


    private static XYZ ToXyz(TopologyPoint point) => new(point.X, point.Y, 0);

    private static TopologyPoint ToTopologyPoint(XYZ point) => new(point.X, point.Y);

    private static void LogMissingExteriorCycle(TopologyStats stats, ILogger? logger)
    {
        logger?.LogWarning(
            "Контур периметра: внешний замкнутый цикл не найден — пересечений={Intersections}, контактов={Contacts}, контактовОтклонено={RejectedContacts}, дублей={Duplicates}, мостов={Bridged}, deg1доPrune={Degree1}, ветвей={Pruned}, graphBridges={GraphBridges}, граней={Faces}, компонент={Components}, gridРасхождений={GridDisagreements}",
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




    private static (List<Line> Lines, int AxisFallbacks) BuildFacadeContour(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, double tolerance, ILogger? logger)
    {
        (List<PlanarContourSide> sides, int axisFallbacks) = BuildFacadeSides(cycle, wallsById, view, logger);

        if (sides.Count != cycle.Edges.Count)
        {
            return ([], axisFallbacks);
        }

        return (BuildContour(sides, view, tolerance, logger), axisFallbacks);
    }


    private static List<Line> BuildAxisContour(TopologyCycle cycle, View view, double tolerance, ILogger? logger)
    {
        var sides = new List<PlanarContourSide>(cycle.Edges.Count);

        foreach (TopologyOrientedEdge oriented in cycle.Edges)
        {
            TopologyPoint direction = (oriented.End - oriented.Start).Normalize();

            if (direction.IsZeroLength())
            {
                logger?.LogWarning("Контур периметра: вырожденная сторона осевого fallback");
                return [];
            }

            sides.Add(new PlanarContourSide(oriented.Start, direction, oriented.Start, oriented.End));
        }

        return BuildContour(sides, view, tolerance, logger);
    }


    private static List<Line> BuildContour(IReadOnlyList<PlanarContourSide> sides, View view, double tolerance, ILogger? logger)
    {
        double shortCurve = view.Document.Application.ShortCurveTolerance;
        IReadOnlyList<TopologyPoint> corners = PlanarContourBuilder.Build(sides, tolerance, shortCurve);

        if (corners.Count < 3)
        {
            logger?.LogWarning("Контур периметра: planar contour не прошёл проверку");
            return [];
        }

        var contour = new List<Line>(corners.Count);

        for (int index = 0; index < corners.Count; index++)
        {
            XYZ start = ToXyz(corners[index]) + (XYZ.BasisZ * view.Origin.Z);
            XYZ end = ToXyz(corners[(index + 1) % corners.Count]) + (XYZ.BasisZ * view.Origin.Z);

            if (!XYZ.IsWithinLengthLimits(start) || !XYZ.IsWithinLengthLimits(end))
            {
                logger?.LogWarning("Контур периметра: координаты стороны {Index} вне допустимых пределов Revit", index);
                return [];
            }

            contour.Add(Line.CreateBound(start, end));
        }

        return contour;
    }


    private static (List<PlanarContourSide> Sides, int AxisFallbacks) BuildFacadeSides(TopologyCycle cycle, IReadOnlyDictionary<long, Wall> wallsById, View view, ILogger? logger)
    {
        var sides = new List<PlanarContourSide>(cycle.Edges.Count);
        var faceCenters = new Dictionary<FacadeKey, XYZ>();
        int axisFallbacks = 0;

        foreach (TopologyOrientedEdge oriented in cycle.Edges)
        {
            if (!wallsById.TryGetValue(oriented.Segment.SourceId, out Wall? wall))
            {
                logger?.LogWarning("Контур периметра: стена {WallId} для topology-рёбер не найдена", oriented.Segment.SourceId);
                return ([], axisFallbacks);
            }

            TopologyPoint planarDirection = (oriented.End - oriented.Start).Normalize();
            XYZ direction = ToXyz(planarDirection);
            XYZ left = XYZ.BasisZ.CrossProduct(direction).Normalize();
            XYZ outward = cycle.Area > 0 ? left.Negate() : left;
            int outwardSide = outward.DotProduct(ToXyz(oriented.Segment.Perpendicular)) >= 0 ? 1 : -1;
            var key = new FacadeKey(wall.Id, outwardSide);
            XYZ graphStart = ToXyz(oriented.Start);
            XYZ graphEnd = ToXyz(oriented.End);
            XYZ faceCenter;

            if (wall.Location is not LocationCurve { Curve: Line axis })
            {
                XYZ midpoint = graphStart + ((graphEnd - graphStart) * 0.5);
                faceCenter = midpoint + (outward * (wall.Width * 0.5));
                axisFallbacks++;
            }
            else if (faceCenters.TryGetValue(key, out XYZ? cachedFaceCenter))
            {
                faceCenter = cachedFaceCenter;
            }
            else if (!WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
                         wall,
                         outward,
                         out _,
                         out faceCenter))
            {
                faceCenter = axis.Evaluate(0.5, true) + (outward * (wall.Width * 0.5));
                axisFallbacks++;
                faceCenters.Add(key, faceCenter);
            }
            else
            {
                faceCenters.Add(key, faceCenter);
            }

            var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
            sides.Add(new PlanarContourSide(
                ToTopologyPoint(facadeOrigin),
                planarDirection,
                ToTopologyPoint(graphStart),
                ToTopologyPoint(graphEnd)));
        }

        return (sides, axisFallbacks);
    }


}

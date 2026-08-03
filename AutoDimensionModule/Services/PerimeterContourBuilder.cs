using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourBuilder
{
    internal sealed record BuildResult(List<Line> Lines, TopologyStats Topology);

    internal static BuildResult Build(PerimeterFindResult perimeter, View view, ILogger? logger = null)
    {
        TopologyBuildResult? topology = perimeter.Topology;

        if (topology?.ExteriorCycle is null)
        {
            TopologyStats stats = topology?.Stats ?? TopologyStats.Empty;
            LogMissingExteriorCycle(stats, logger);
            return new BuildResult([], stats);
        }

        var perimeterIds = new HashSet<long>(
            perimeter.Elements.Select(element => PerimeterElementFinder.GetRawElementId(element.Id)));
        TopologyCycle cycle = topology.ExteriorCycle;
        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var lines = new List<Line>(cycle.Edges.Count);

        for (int index = 0; index < cycle.Edges.Count; index++)
        {
            TopologyOrientedEdge oriented = cycle.Edges[index];

            if (!perimeterIds.Contains(oriented.Segment.SourceId))
            {
                logger?.LogWarning(
                    "Контур периметра: topology-ребро {Index} принадлежит невыбранному элементу {ElementId}",
                    index,
                    oriented.Segment.SourceId);
                return new BuildResult([], topology.Stats);
            }

            var start = new XYZ(oriented.Start.X, oriented.Start.Y, elevation);
            var end = new XYZ(oriented.End.X, oriented.End.Y, elevation);

            if (!XYZ.IsWithinLengthLimits(start) || !XYZ.IsWithinLengthLimits(end))
            {
                logger?.LogWarning(
                    "Контур периметра: координаты topology-ребра {Index} элемента {ElementId} вне допустимых пределов Revit",
                    index,
                    oriented.Segment.SourceId);
                return new BuildResult([], topology.Stats);
            }

            if (start.DistanceTo(end) < shortCurveTolerance)
            {
                logger?.LogWarning(
                    "Контур периметра: topology-ребро {Index} элемента {ElementId} короче ShortCurveTolerance",
                    index,
                    oriented.Segment.SourceId);
                return new BuildResult([], topology.Stats);
            }

            lines.Add(Line.CreateBound(start, end));
        }

        return new BuildResult(lines, topology.Stats);
    }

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
}

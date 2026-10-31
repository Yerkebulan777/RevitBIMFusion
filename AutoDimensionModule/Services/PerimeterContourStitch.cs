using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourStitch
{
    // Hanging walls join the contour walls: a collinear facade gap leaves both its sides out of the edges.
    internal static List<WallContourSourceSegment> FacadeSources(
        IReadOnlyList<WallContourSourceSegment> sources,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments,
        WallContourBuildResult contour)
    {
        HashSet<long> contourWallIds = [.. contour.Edges
            .Where(static edge => edge.Kind == WallContourEdgeKind.Wall)
            .Select(static edge => edge.SourceId)
            .Concat(contour.Hangs.Select(static hang => hang.SourceId))];

        HashSet<long> excludedIds =
        [
            .. contour.Dropped.Select(static info => info.SourceId),
            .. columnAxisSegments.Select(static segment => segment.SourceId),
            .. sources.GroupBy(static segment => segment.SourceId).Where(static group => group.Count() >= 2).Select(static group => group.Key),
        ];

        return [.. sources.Where(source => contourWallIds.Contains(source.SourceId) && !excludedIds.Contains(source.SourceId))];
    }
}

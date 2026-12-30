using GeometryUtils;

namespace AutoDimensionModule.Perimeter;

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

    // The greedy stitch may detour through a hanging interior wall and still close; such a ring skips a closer wall.
    internal static bool KeepsCloserWalls(
        WallContourBuildResult closer,
        WallContourBuildResult stitched,
        IReadOnlyList<WallContourSourceSegment> stitchSources)
    {
        HashSet<long> available = [.. stitchSources.Select(static source => source.SourceId)];
        HashSet<long> used = [.. stitched.Edges.Select(static edge => edge.SourceId)];
        return closer.Edges
            .Where(static edge => edge.Kind == WallContourEdgeKind.Wall)
            .All(edge => !available.Contains(edge.SourceId) || used.Contains(edge.SourceId));
    }
}

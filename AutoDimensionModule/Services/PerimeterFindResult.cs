using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed record PerimeterFindResult(
    int SelectedCount,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments,
    GridFloodFill? FloodGrid);

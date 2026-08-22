using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed record PerimeterFindResult(
    IReadOnlyList<ElementId> ElementIds,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments,
    GridFloodFill? FloodGrid)
{
    public int SelectedCount => ElementIds.Count;
}

using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Результат поиска периметра: элементы и сырые осевые участки (merge — в
/// <see cref="PerimeterContour"/>). <see cref="FloodGrid"/> переиспользуется для выбора
/// стороны offset, см. <see cref="PerimeterContourOffset"/>.
/// </summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments,
    GridFloodFill? FloodGrid);

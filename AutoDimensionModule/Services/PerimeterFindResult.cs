using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Результат поиска периметра: элементы и сырые (не слитые) осевые участки.
/// Merge коллинеарных участков выполняет <see cref="PerimeterContour"/> — здесь только
/// результат flood-отбора и подготовка осей.
/// <see cref="FloodGrid"/> — та же сетка, что фильтровала периметр; переиспользуется на шаге 1c
/// для выбора стороны offset (наружу), см. <see cref="PerimeterContourOffset"/>.
/// </summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments,
    GridFloodFill? FloodGrid);

using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Результат поиска периметра: элементы и сырые (не слитые) осевые участки.
/// Merge коллинеарных участков выполняет <see cref="PerimeterContour"/> — здесь только
/// результат flood-отбора и подготовка осей.
/// </summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments);

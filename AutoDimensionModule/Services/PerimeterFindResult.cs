using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>Результат поиска периметра: элементы, осевые участки контура (стены + оси колонн) и исходные оси колонн до merge.</summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> WallContourSegments,
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments);

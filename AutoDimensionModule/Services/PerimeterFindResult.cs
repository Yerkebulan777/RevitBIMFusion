using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>Результат поиска периметра: элементы и готовые наружные участки найденных стен.</summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> WallContourSegments);

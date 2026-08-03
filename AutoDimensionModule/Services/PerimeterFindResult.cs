using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Результат единого поиска периметра: элементы, outside-grid, topology и диагностические счётчики.</summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    GridFloodFill? Grid,
    TopologyBuildResult? Topology);

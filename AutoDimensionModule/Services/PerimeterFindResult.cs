using AutoDimensionTopology;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

/// <summary>Результат единого поиска периметра: элементы, outside-grid, topology и диагностические счётчики.</summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    GridFloodFill? Grid,
    TopologyBuildResult? Topology,
    int FloodCandidateWalls,
    int SourceWalls,
    int SourceSegments);

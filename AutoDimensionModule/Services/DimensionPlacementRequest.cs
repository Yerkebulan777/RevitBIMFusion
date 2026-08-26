using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionPlacementRequest(Line Line, IReadOnlyList<long> Ids, DimensionType Type, DimensionTextLayoutContext Layout);

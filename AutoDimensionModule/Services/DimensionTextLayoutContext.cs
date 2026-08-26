using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextLayoutContext(XYZ Along, XYZ Perpendicular, DimensionTextChainKind Kind);

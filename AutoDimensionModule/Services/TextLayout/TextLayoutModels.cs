using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegment(double Length, XYZ Center);

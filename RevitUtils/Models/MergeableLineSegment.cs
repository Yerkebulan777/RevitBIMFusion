using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Отрезок в канонической системе координат (Direction × Perpendicular) для merge.</summary>
public sealed record MergeableLineSegment<T>(
    Line Segment,
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    T Payload);

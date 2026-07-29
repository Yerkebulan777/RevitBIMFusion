using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Группа объединённых параллельных/коллинеарных отрезков.</summary>
public sealed record MergedLineGroup<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    Line MergedSegment,
    IReadOnlyList<T> Payloads);

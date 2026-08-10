using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Группа объединённых параллельных/коллинеарных отрезков: общие оси, взвешенный по длине
/// perp-offset и объединённый along-интервал; Revit-линия строится вызывающим.</summary>
public sealed record MergedLineGroup<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    IReadOnlyList<T> Payloads);

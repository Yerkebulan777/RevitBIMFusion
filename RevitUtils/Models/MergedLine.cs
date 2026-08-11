using Autodesk.Revit.DB;

namespace RevitUtils.Models;

// WHY: frozen-zone shim MergedLine<T> (XYZ) — новый код: GeometryUtils.IParallelLineSegment<T> / свой record
[Obsolete("Use GeometryUtils.IParallelLineSegment<T> with GeometryUtils.ParallelLineMerger")]
public sealed record MergedLine<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);

using Autodesk.Revit.DB;

namespace RevitUtils.Models;

// WHY: frozen-zone shim MergedLine<T> (XYZ) — новый код: GeometryUtils.CanonicalLine<T>
[Obsolete("Use GeometryUtils.CanonicalLine<T>")]
public sealed record MergedLine<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);

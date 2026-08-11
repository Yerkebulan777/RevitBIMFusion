using Autodesk.Revit.DB;

namespace RevitUtils.Models;

// WHY: frozen-zone shim MergedLine<T> (XYZ) — forwarding в GeometryUtils
[Obsolete("Use GeometryUtils.MergedLine<T>")]
public sealed record MergedLine<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);

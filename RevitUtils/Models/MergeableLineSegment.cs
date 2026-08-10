using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Отрезок в канонической системе координат (Direction × Perpendicular) для merge.
/// Line-источник в record не хранится: merge оперирует только каноническими координатами,
/// а построение итоговой Revit-линии — у вызывающего (CanonicalLineBuilder).</summary>
public sealed record MergeableLineSegment<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    T Payload);

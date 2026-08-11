using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Линия в канонической системе координат (Direction × Perpendicular) для merge —
/// единственный тип на вход и на выход <see cref="Helpers.ParallelLineMerger.Merge{T}"/>.
/// На вход: Payloads = [payload], PerpOffset — от CreateSegment или от CollapseGroup (таблица).
/// На выход (группа): Payloads — флэттен членов, PerpOffset — взвешенный центроид
/// (SegmentMergePredicate.WeightedPerpOffset); построение итоговой Revit-линии — у вызывающего.</summary>
public sealed record MergedLine<T>(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);

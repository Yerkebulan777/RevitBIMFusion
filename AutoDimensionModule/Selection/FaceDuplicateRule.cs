using AutoDimensionModule.Lines;
using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Selection;

// The two ways AutoDIM decides that faces of different lines or chains repeat each other.
internal static class FaceDuplicateRule
{
    // Geometric duplicate: the position along the shared axis alone, any host element, any Id, any weight.
    internal static bool IsGeometric(double distanceMm) => Math.Abs(distanceMm) <= DimensionThresholds.FaceGeometryMm + 1e-9;

    // Дубль грани для FaceDuplicates: если обе грани с хостом и весом выше Auxiliary (Insulation, RoomHole, Brickwork) — сравниваются по Id хоста;
    // если хотя бы у одной грань без хоста или вес Auxiliary и ниже (Grid, Invisible, Unknown) — сравниваются геометрически.
    internal static bool IsDuplicate(FaceDuplicates.Owner first, FaceDuplicates.Owner second, double distanceMm)
        => first.HostId != 0 && second.HostId != 0 && first.Weight < BoundaryWeight.Auxiliary && second.Weight < BoundaryWeight.Auxiliary
            ? IsSameHost(first.HostId, second.HostId, distanceMm)
            : IsGeometric(distanceMm);

    // Host duplicate: the same wall host Id (0 = unknown) at a tighter position; one matching face is enough for two lines to be duplicates under either rule.
    internal static bool IsSameHost(long firstHostId, long secondHostId, double distanceMm)
        => firstHostId != 0 && firstHostId == secondHostId && Math.Abs(distanceMm) <= DimensionThresholds.FaceHostMm + 1e-9;

    // DimStep.Dimensions duplicate rule (independent of BoundaryWeight):
    // same non-zero HostId within FaceHostMm along and 3000 mm across, or geometric within FaceGeometryMm along and 1500 mm across.
    internal static bool IsStage12Duplicate(long firstHostId, long secondHostId, double alongDistanceMm, double perpDistanceMm)
        => firstHostId != 0 && firstHostId == secondHostId
            ? IsSameHost(firstHostId, secondHostId, alongDistanceMm) && perpDistanceMm <= DimensionThresholds.MergeMaxPerpMm * 2 + 1e-9
            : IsGeometric(alongDistanceMm) && perpDistanceMm <= DimensionThresholds.MergeMaxPerpMm + 1e-9;
}

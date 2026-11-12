using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// The two ways AutoDIM decides that faces of different lines or chains repeat each other.
internal static class FaceDuplicateRule
{
    // Geometric duplicate: the position along the shared axis alone, any host element, any Id, any weight.
    internal static bool IsGeometric(double distanceMm) => Math.Abs(distanceMm) <= DimensionThresholds.FaceGeometryMm + 1e-9;

    // Дубль грани для FaceDuplicates: грани с одинаковым весом выше Auxiliary (Insulation, RoomHole, Brickwork) и хостом сравниваются по Id хоста;
    // грани с разным весом, Auxiliary (оси Grid тоже) и грань без хоста сравниваются геометрически.
    internal static bool IsDuplicate(FaceDuplicates.Owner first, FaceDuplicates.Owner second, double distanceMm)
        => first.HostId != 0 && second.HostId != 0 && first.Weight == second.Weight && first.Weight < BoundaryWeight.Auxiliary
            ? IsSameHost(first.HostId, second.HostId, distanceMm)
            : IsGeometric(distanceMm);

    // Host duplicate: the same wall host Id (0 = unknown) at a tighter position; one such face is enough for two lines to be duplicates,
    // geometric duplicates need two.
    internal static bool IsSameHost(long firstHostId, long secondHostId, double distanceMm)
        => firstHostId != 0 && firstHostId == secondHostId && Math.Abs(distanceMm) <= DimensionThresholds.FaceHostMm + 1e-9;
}

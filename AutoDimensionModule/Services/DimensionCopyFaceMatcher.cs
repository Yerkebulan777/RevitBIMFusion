using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Подбор одной целевой грани/оси на каждый witness исходного размера. Сравнивается плоскость
/// (координата вдоль линии и смещение по нормали), а не только HostId: две грани одной стены различаются.
/// </summary>
internal static class DimensionCopyFaceMatcher
{
    internal sealed record Pick(Reference Reference, long HostId, bool IsGrid, double Along, double Offset, string StableKey);

    internal sealed record Outcome(DimensionCopyStatus Status, IReadOnlyList<Pick> Picks, string Detail);

    internal static Outcome Match(
        DimensionCopyTargetIndex index,
        CopyLinePlan line,
        IReadOnlyList<CopyWitness> witnesses,
        IReadOnlyList<CopyHostAxis> targets,
        DimensionCopyTolerances tolerances)
    {
        var picks = new Pick[witnesses.Count];
        for (int position = 0; position < witnesses.Count; position++)
        {
            DimensionCopyStatus status = witnesses[position].IsGrid
                ? TryPickGrid(index, line, witnesses[position], targets[position], tolerances, out Pick pick, out string detail)
                : TryPickWall(index, line, witnesses[position], targets[position], tolerances, out pick, out detail);
            if (status != DimensionCopyStatus.Ready)
            {
                return new Outcome(status, [], "witness " + position + ": " + detail);
            }

            picks[position] = pick;
        }

        return new Outcome(DimensionCopyStatus.Ready, picks, string.Empty);
    }

    private static DimensionCopyStatus TryPickGrid(
        DimensionCopyTargetIndex index,
        CopyLinePlan line,
        CopyWitness witness,
        CopyHostAxis host,
        DimensionCopyTolerances tolerances,
        out Pick pick,
        out string detail)
    {
        pick = null!;
        if (DimensionCopyGeometry.CrossingAlong(line, host.Start, host.Direction, host.Length) is not double along)
        {
            detail = "grid " + host.HostId + " does not cross the line";
            return DimensionCopyStatus.FaceNotFound;
        }

        double delta = Math.Abs(along - witness.Along);
        if (delta > tolerances.PositionFt)
        {
            detail = "grid " + host.HostId + " moved by " + UnitManager.FootToMm(delta) + " mm";
            return DimensionCopyStatus.FaceNotFound;
        }

        if (index.GetGridReference(host.HostId) is not Reference reference)
        {
            detail = "grid " + host.HostId + ": no geometry reference in the view";
            return DimensionCopyStatus.FaceNotFound;
        }

        pick = new Pick(reference, host.HostId, IsGrid: true, along, 0, index.StableKey(reference));
        detail = string.Empty;
        return DimensionCopyStatus.Ready;
    }

    private static DimensionCopyStatus TryPickWall(
        DimensionCopyTargetIndex index,
        CopyLinePlan line,
        CopyWitness witness,
        CopyHostAxis host,
        DimensionCopyTolerances tolerances,
        out Pick pick,
        out string detail)
    {
        pick = null!;
        List<PlanLineDimensioner.FaceCandidate> candidates = index.CollectWallCandidates(line, host.HostId, out string? miss);
        if (candidates.Count == 0)
        {
            detail = "wall " + host.HostId + ": " + (miss ?? "no candidates");
            return DimensionCopyStatus.FaceNotFound;
        }

        // Смещение центра грани зависит от длины стены, а она на этажах разная: решает только плоскость.
        // Куски одной плоскости (проём, стык) дают один размер; ближайший по смещению — детерминированный выбор.
        PlanLineDimensioner.FaceCandidate chosen = default;
        double chosenAlong = 0, chosenOffset = 0, chosenGap = double.MaxValue;
        foreach (PlanLineDimensioner.FaceCandidate candidate in candidates)
        {
            XYZ center = PlanarMath.Centroid(candidate.Face.Corners);
            double along = line.Along(center);
            double offset = line.Offset(center);
            double gap = Math.Abs(offset - witness.Offset);
            if (Math.Abs(along - witness.Along) <= tolerances.PositionFt && gap < chosenGap)
            {
                chosen = candidate;
                (chosenAlong, chosenOffset, chosenGap) = (along, offset, gap);
            }
        }

        if (chosenGap == double.MaxValue)
        {
            detail = "wall " + host.HostId + ": no face at the source witness position";
            return DimensionCopyStatus.FaceNotFound;
        }

        pick = new Pick(
            chosen.Face.Reference,
            chosen.Face.HostId,
            IsGrid: false,
            chosenAlong,
            chosenOffset,
            index.StableKey(chosen.Face.Reference));
        detail = string.Empty;
        return DimensionCopyStatus.Ready;
    }
}

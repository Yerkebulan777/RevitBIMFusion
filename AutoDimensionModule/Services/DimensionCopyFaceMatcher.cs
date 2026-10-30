using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Подбор одной целевой грани/оси на каждый witness исходного размера. Стена ищется сразу по грани:
/// та же плоскость вдоль линии и перекрытие поперёк линии; ось — по сопоставленному Grid.
/// </summary>
internal static class DimensionCopyFaceMatcher
{
    internal sealed record Pick(Reference Reference, long HostId, bool IsGrid, double Along, double Offset, string StableKey);

    internal sealed record Outcome(DimensionCopyStatus Status, IReadOnlyList<Pick> Picks, string Detail);

    /// <param name="grids">Целевая ось по Id исходной оси; стены сюда не входят.</param>
    internal static Outcome Match(
        DimensionCopyTargetIndex index,
        CopyLinePlan line,
        IReadOnlyList<CopyWitness> witnesses,
        IReadOnlyDictionary<long, CopyHostAxis> grids,
        DimensionCopyTolerances tolerances)
    {
        var picks = new Pick[witnesses.Count];
        for (int position = 0; position < witnesses.Count; position++)
        {
            CopyWitness witness = witnesses[position];
            DimensionCopyStatus status;
            Pick pick;
            string detail;
            if (!witness.IsGrid)
            {
                status = TryPickWall(index, line, witness, tolerances, out pick, out detail);
            }
            else if (grids.TryGetValue(witness.HostId, out CopyHostAxis grid))
            {
                status = TryPickGrid(index, line, witness, grid, tolerances, out pick, out detail);
            }
            else
            {
                status = DimensionCopyStatus.HostNotFound;
                pick = null!;
                detail = "grid " + witness.HostId + " is not matched";
            }

            if (status != DimensionCopyStatus.Ready)
            {
                return new Outcome(status, [], "witness " + position + ": " + detail);
            }

            picks[position] = pick;
        }

        return new Outcome(DimensionCopyStatus.Ready, picks, string.Empty);
    }

    internal static string FormatMm(double feet) => UnitManager.FootToMm(feet, 2).ToString("0.##", CultureInfo.InvariantCulture);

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
        if (DimensionCopyGeometry.CrossingAlong(line, host.Start, host.Direction, host.Length, bounded: false) is not double along)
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

    /// <summary>
    /// Нет ни одной параллельной грани рядом — host-not-found; грани есть, но не в плоскости
    /// источника — face-not-found с ближайшим отклонением, чтобы по логу было видно «сдвинута на N мм»;
    /// грань в плоскости, но без перекрытия поперёк линии — face-not-found с зазором.
    /// </summary>
    private static DimensionCopyStatus TryPickWall(
        DimensionCopyTargetIndex index,
        CopyLinePlan line,
        CopyWitness witness,
        DimensionCopyTolerances tolerances,
        out Pick pick,
        out string detail)
    {
        pick = null!;
        List<DimensionCopyTargetIndex.WallFace> faces = index.CollectWallFaces(line, witness, tolerances, out int outsideCut);
        string cut = outsideCut > 0 ? "; " + outsideCut + " face(s) outside the cut plane" : string.Empty;
        if (faces.Count == 0)
        {
            detail = "no wall face at the place of source wall " + witness.HostId + cut;
            return DimensionCopyStatus.HostNotFound;
        }

        List<CopyFacePlan> plans = [.. faces.Select(static candidate => candidate.Plan)];
        int chosen = DimensionCopyGeometry.SelectFace(witness, plans, tolerances);
        if (chosen < 0)
        {
            double nearest = plans.Min(plan => DimensionCopyGeometry.PlaneDelta(witness, plan));
            if (nearest > tolerances.PositionFt)
            {
                detail = "wall " + witness.HostId + ": plane shifted, nearest parallel face "
                    + FormatMm(nearest) + " mm off (tolerance " + FormatMm(tolerances.PositionFt) + " mm)" + cut;
            }
            else
            {
                double gap = -plans.Where(plan => DimensionCopyGeometry.PlaneDelta(witness, plan) <= tolerances.PositionFt)
                    .Max(plan => DimensionCopyGeometry.Overlap(witness, plan));
                detail = "wall " + witness.HostId + ": plane matches but no overlap across the line, gap "
                    + FormatMm(gap) + " mm" + cut;
            }
            return DimensionCopyStatus.FaceNotFound;
        }

        DimensionCopyTargetIndex.WallFace best = faces[chosen];
        pick = new Pick(
            best.Reference,
            best.Plan.HostId,
            IsGrid: false,
            best.Plan.Along,
            (best.Plan.OffsetMin + best.Plan.OffsetMax) / 2,
            index.StableKey(best.Reference));
        detail = string.Empty;
        return DimensionCopyStatus.Ready;
    }
}

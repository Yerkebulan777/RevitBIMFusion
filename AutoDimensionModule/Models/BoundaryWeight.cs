using AutoDimensionModule.Core;

namespace AutoDimensionModule.Models;

internal enum BoundaryWeight
{
    Insulation = 1,
    RoomHole = 2,
    Brickwork = 3,
    Auxiliary = 4,
    Invisible = 5,
}

internal static class BoundaryWeightExtensions
{
    internal static BoundaryWeight NormalizeUnknown(this BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation or BoundaryWeight.RoomHole or BoundaryWeight.Brickwork
            or BoundaryWeight.Auxiliary or BoundaryWeight.Invisible => weight,
        _ => BoundaryWeight.Invisible,
    };

    internal static bool CanRemoveForTextLayout(this BoundaryWeight weight)
        => weight is not (BoundaryWeight.Insulation or BoundaryWeight.RoomHole or BoundaryWeight.Brickwork);

    public static double GetMinLengthMm(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => DimensionThresholds.InsulationMinLengthMm,
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, null),
        };

    public static double GetMinLengthMm(this BoundaryWeight weight, bool cardinal)
        => weight.GetMinLengthMm();

    public static double GetMergeGapMm(BoundaryWeight left, BoundaryWeight right) => (GetMergeToleranceMm(left) + GetMergeToleranceMm(right)) / 2.0;

    private static double GetMergeToleranceMm(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => DimensionThresholds.InsulationMergePerpMm,
        BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMergePerpMm,
        BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMergePerpMm,
        BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMergePerpMm,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Невидимая линия в склейку не входит."),
    };

    public static BoundaryWeight ChooseHigherPriority(this BoundaryWeight left, BoundaryWeight right)
        => left == BoundaryWeight.RoomHole && right != BoundaryWeight.Invisible ? right
            : right == BoundaryWeight.RoomHole && left != BoundaryWeight.Invisible ? left
            : left < right ? left : right;

    public static BoundaryWeight ChooseHigherPriority(this IEnumerable<BoundaryWeight> weights)
        => weights.Aggregate(ChooseHigherPriority);
}

internal readonly record struct BoundaryWeightSelection(BoundaryWeight Weight, long HostId, string Why)
{
    internal static BoundaryWeightSelection ChoosePreferredBoundary(BoundaryWeightSelection? current, BoundaryWeightSelection candidate, long preferredHostId)
    {
        if (current is not { } selected)
        {
            return candidate;
        }

        BoundaryWeight combined = selected.Weight.ChooseHigherPriority(candidate.Weight);
        bool preferHost = candidate.Weight == selected.Weight
            && (selected.HostId == 0 || candidate.HostId == preferredHostId
                || (selected.HostId != preferredHostId && candidate.HostId < selected.HostId));
        return combined != selected.Weight || preferHost ? candidate with { Weight = combined } : selected;
    }
}

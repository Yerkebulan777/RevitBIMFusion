using AutoDimensionModule.Core;

namespace AutoDimensionModule.Models;

// Меньше — выше приоритет. Свой Id линии не переразрешается. RoomHole остаётся, только если все части — проём.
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
    public static double MinLengthMm(this BoundaryWeight weight, bool cardinal)
        => (weight switch
        {
            BoundaryWeight.Insulation => DimensionThresholds.InsulationMinLengthMm,
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, null),
        }) * (cardinal ? 1 : 2);

    public static double MergePerpGapMm(BoundaryWeight left, BoundaryWeight right) => (MergePerpMm(left) + MergePerpMm(right)) / 2.0;

    // Вложенные и выбор победителя: разный вес — порог вдвое.
    // Слияние попутных порог уже берёт по весу и этот метод не зовёт.
    public static double JoinPerpMm(double thresholdMm, BoundaryWeight left, BoundaryWeight right)
        => left == right ? thresholdMm : thresholdMm / 2.0;

    private static double MergePerpMm(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => DimensionThresholds.InsulationMergePerpMm,
        BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMergePerpMm,
        BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMergePerpMm,
        BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMergePerpMm,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Невидимая линия в склейку не входит."),
    };

    // RoomHole не повышает вес: проём уступает любому видимому.
    public static BoundaryWeight Combine(this BoundaryWeight left, BoundaryWeight right)
        => left == BoundaryWeight.RoomHole && right != BoundaryWeight.Invisible ? right
            : right == BoundaryWeight.RoomHole && left != BoundaryWeight.Invisible ? left
            : left < right ? left : right;

    public static BoundaryWeight Combine(this IEnumerable<BoundaryWeight> weights)
        => weights.Aggregate(Combine);
}

internal readonly record struct BoundaryWeightSelection(BoundaryWeight Weight, long HostId, string Why)
{
    // Один выбор для обычного пересчёта и очистки: прежний хост выигрывает равный вес, иначе меньший Id.
    internal static BoundaryWeightSelection Choose(BoundaryWeightSelection? current, BoundaryWeightSelection candidate, long preferredHostId)
    {
        if (current is not { } selected)
        {
            return candidate;
        }

        BoundaryWeight combined = selected.Weight.Combine(candidate.Weight);
        bool preferHost = candidate.Weight == selected.Weight
            && (selected.HostId == 0 || candidate.HostId == preferredHostId
                || (selected.HostId != preferredHostId && candidate.HostId < selected.HostId));
        return combined != selected.Weight || preferHost ? candidate with { Weight = combined } : selected;
    }
}

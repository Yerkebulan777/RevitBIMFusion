using AutoDimensionModule.Core;

namespace AutoDimensionModule.Models;

// Меньшее значение — выше приоритет. Вес линии — Combine веса при создании и дописанных BoundaryElementId.
// Вес сегмента не переразрешается. Чистый RoomHole (все сегменты RoomHole) — для hole-пар.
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
            BoundaryWeight.Invisible => DimensionThresholds.InvisibleMinLengthMm,
            _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, null),
        }) * (cardinal ? 1 : 2);

    public static double MergePerpGapMm(BoundaryWeight left, BoundaryWeight right) => (MergePerpMm(left) + MergePerpMm(right)) / 2.0;

    private static double MergePerpMm(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => DimensionThresholds.InsulationMergePerpMm,
        BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMergePerpMm,
        BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMergePerpMm,
        BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMergePerpMm,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Невидимая линия в склейку не входит."),
    };

    // Вес двух граней одной линии: лучший, но RoomHole его не повышает — уступает любому видимому весу.
    // RoomHole остаётся только с RoomHole или Invisible: проём не пропадает.
    public static BoundaryWeight Combine(this BoundaryWeight left, BoundaryWeight right)
        => left == BoundaryWeight.RoomHole && right != BoundaryWeight.Invisible ? right
            : right == BoundaryWeight.RoomHole && left != BoundaryWeight.Invisible ? left
            : left < right ? left : right;

    public static BoundaryWeight Combine(this IEnumerable<BoundaryWeight> weights)
        => weights.Aggregate(Combine);
}

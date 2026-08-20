namespace AutoDimensionModule.Services;

// Угловые допуски room-линий — единственное место градусов.
internal static class RoomLineAngleTolerance
{
    // Параллельность осей и сонаправленность inward-нормалей: merge (2.8 / 3 / 6),
    // hole/nested (7), IFC-петля, ray-fallback, дотяг до стены/Grid (7 / 8).
    internal const double MergePairDegrees = 0.5;

    internal static readonly double MergePairParallelSin =
        Math.Sin(MergePairDegrees * Math.PI / 180.0);

    internal static readonly double CoDirectionalMinDot =
        Math.Cos(MergePairDegrees * Math.PI / 180.0);

    internal static bool AreCoDirectional(double perpendicularDot) =>
        perpendicularDot >= CoDirectionalMinDot;
}

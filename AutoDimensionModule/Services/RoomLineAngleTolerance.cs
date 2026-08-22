namespace AutoDimensionModule.Services;

// Угловые допуски room-линий — единственное место градусов.
internal static class RoomLineAngleTolerance
{
    // Параллельность осей и сонаправленность inward-нормалей: merge (2.8 / 2 / 6),
    // hole/nested (7), IFC-петля, ray-fallback, дотяг до стены/Grid (3 / 7), Id размеров (7),
    // Id вдоль периметра (шаг 3). Геометрия контура периметра — ContourParallelToleranceDeg 3°.
    internal const double MergePairDegrees = 0.5;

    internal static readonly double MergePairParallelSin =
        Math.Sin(MergePairDegrees * Math.PI / 180.0);

    internal static readonly double CoDirectionalMinDot =
        Math.Cos(MergePairDegrees * Math.PI / 180.0);

    internal static bool AreCoDirectional(double perpendicularDot) =>
        perpendicularDot >= CoDirectionalMinDot;
}

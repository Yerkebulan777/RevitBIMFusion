namespace AutoDimensionModule.Services;

// Угловые допуски room-линий — единственное место градусов.
internal static class RoomLineAngleTolerance
{
    // Параллельность hole-пар и nested-фильтра (шаг 7).
    internal const double Degrees = 3.0;

    // Пара merge (шаги 2.8 / 3 / 6): параллельность осей и сонаправленность нормалей.
    internal const double MergePairDegrees = 0.5;

    internal static readonly double MergePairParallelSin =
        Math.Sin(MergePairDegrees * Math.PI / 180.0);

    internal static readonly double CoDirectionalMinDot =
        Math.Cos(MergePairDegrees * Math.PI / 180.0);

    internal static bool AreCoDirectional(double perpendicularDot) =>
        perpendicularDot >= CoDirectionalMinDot;
}

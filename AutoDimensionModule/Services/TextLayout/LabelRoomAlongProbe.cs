namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelRoomAlongProbe
{
    internal const int MaxAlongProbeMultiples = 5;

    // На одном кольце сначала Negative. maxFt не ниже stepFt — иначе цикл пуст.
    internal static (T? Home, AlongDirection Along) TryNearest<T>(
        LabelPoint center,
        LabelPoint along,
        double stepFt,
        double maxFt,
        Func<LabelPoint, T?> atPoint)
        where T : class
    {
        if (!(stepFt > 0))
        {
            return (null, AlongDirection.None);
        }

        maxFt = Math.Max(maxFt, stepFt);
        for (double dist = stepFt; dist <= maxFt + LabelLayoutConfig.GeometryToleranceFt; dist += stepFt)
        {
            T? negative = atPoint(center - (along * dist));
            if (negative is not null)
            {
                return (negative, AlongDirection.Negative);
            }

            T? positive = atPoint(center + (along * dist));
            if (positive is not null)
            {
                return (positive, AlongDirection.Positive);
            }
        }

        return (null, AlongDirection.None);
    }
}

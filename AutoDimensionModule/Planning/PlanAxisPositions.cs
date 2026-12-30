namespace AutoDimensionModule.Planning;

internal static class PlanAxisPositions
{
    internal const double StepMm = 250;
    internal const double MaxShiftMm = 1000;

    internal static double[] BuildAxes(double origin, double sign, int steps, Func<double, bool> allowed)
    {
        var axes = new List<double> { origin };
        int count = Math.Min(steps, (int)(MaxShiftMm / StepMm));
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            for (int step = 1; step <= count; step++)
            {
                double shiftMm = side * step * StepMm;
                if (!allowed(shiftMm))
                {
                    break;
                }
                axes.Add(origin + sign * shiftMm);
            }
        }
        return [.. axes];
    }
}

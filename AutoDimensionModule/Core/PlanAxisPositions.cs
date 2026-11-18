namespace AutoDimensionModule.Core;

internal static class PlanAxisPositions
{
    internal const double StepMm = 250;
    internal const double MaxShiftMm = 1000;

    internal static double[] BuildAxes(double origin, double sign, int steps, Func<double, bool> allowed)
    {
        var axes = new List<double> { origin };
        int count = Math.Min(steps, (int)(MaxShiftMm / StepMm));
        for (int step = 1; step <= count; step++)
        {
            double shiftMm = step * StepMm;
            if (!allowed(shiftMm))
            {
                break;
            }
            axes.Add(origin + sign * shiftMm);
        }
        return [.. axes];
    }

    internal static bool IsAllowedShift(double shiftMm)
    {
        double rounded = Math.Round(shiftMm / StepMm) * StepMm;
        return rounded >= 0 && rounded <= MaxShiftMm && Math.Abs(shiftMm - rounded) <= 1e-6;
    }
}

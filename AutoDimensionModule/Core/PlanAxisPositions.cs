using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;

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

    internal static bool StaysWithinOriginalAxisCap(DimLine line, ChainFact[] original, TraceIds traceIds, int[] parents, Func<int, double>? fineShiftOf = null)
    {
        HashSet<int> ancestors = [];
        foreach (int parent in parents)
        {
            Visit(parent);
        }

        foreach (ChainFact fact in original.Where(fact => ancestors.Contains(fact.TraceId)))
        {
            double fine = fineShiftOf?.Invoke(fact.TraceId) ?? 0;
            XYZ normal = new(-fact.Dy, fact.Dx, 0);
            double alignment = fact.ShiftNormal.X * normal.X + fact.ShiftNormal.Y * normal.Y;
            double sign = alignment < 0 ? -1 : 1;
            foreach (double along in new[] { line.AlongMin, line.AlongMax })
            {
                XYZ point = line.Direction * along + line.ShiftNormal * line.PerpOffset;
                double shiftMm = (UnitManager.FootToMm(point.DotProduct(normal)) - fact.PerpMm) * sign;
                if (shiftMm > MaxShiftMm + 1e-6 || !IsAllowedShift(shiftMm - fine))
                {
                    return false;
                }
            }
        }

        return true;

        void Visit(int id)
        {
            if (ancestors.Add(id) && traceIds.TryGetParents(id, out int[] source))
            {
                foreach (int parent in source)
                {
                    Visit(parent);
                }
            }
        }
    }

}

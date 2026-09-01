using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services.TextLayout;

internal enum TextLayoutPlacementTier
{
    Long = 0,
    Terminal = 1,
    Row = 2,
}

internal static class TextLayoutShortGroups
{
    internal static (double[] AlongU, double[] AlongShifts, TextLayoutPlacementTier[] PlacementTiers) Plan(IReadOnlyList<TextLayoutSegment> segments, XYZ along, double width)
    {
        double[] alongU = new double[segments.Count];

        for (int i = 0; i < segments.Count; i++)
        {
            alongU[i] = segments[i].Center.DotProduct(along);
        }

        return Plan(segments, alongU, width);
    }

    internal static (double[] AlongU, double[] AlongShifts, TextLayoutPlacementTier[] PlacementTiers) Plan(IReadOnlyList<TextLayoutSegment> segments, double[] alongU, double width)
    {
        int count = segments.Count;
        var tiers = new TextLayoutPlacementTier[count];
        double[] shifts = new double[count];
        
        if (count == 0)
        {
            return (alongU, shifts, tiers);
        }

        double chainMid = (alongU[0] + alongU[^1]) / 2;
        for (int i = 0; i < count;)
        {
            if (segments[i].Length > width)
            {
                tiers[i] = TextLayoutPlacementTier.Long;
                i++;
                continue;
            }

            int start = i;
            double lengthSum = 0;
            while (i < count && segments[i].Length <= width)
            {
                lengthSum += segments[i].Length;
                i++;
            }

            int size = i - start;
            int end = start + size - 1;
            TextLayoutPlacementTier tier = start == 0 ^ end == count - 1
                ? TextLayoutPlacementTier.Terminal
                : TextLayoutPlacementTier.Row;
            double runMid = (alongU[start] + alongU[end]) / 2;
            double module = Math.Min((width + (lengthSum / size)) / 3, width);
            int terminalSign = alongU[start == 0 ? start : end].CompareTo(chainMid) is int byEnd and not 0
                ? byEnd
                : start == 0 ? -1 : 1;

            for (int local = 0; local < size; local++)
            {
                int index = start + local;
                tiers[index] = tier;
                int rankFromEdge = Math.Min(local + 1, size - local);
                int sign = tier == TextLayoutPlacementTier.Terminal
                    ? terminalSign
                    : alongU[index].CompareTo(runMid) is int byRun and not 0
                        ? byRun
                        : alongU[index].CompareTo(chainMid);
                shifts[index] = sign * (size - rankFromEdge) * module;
            }
        }

        return (alongU, shifts, tiers);
    }
}

using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services.TextLayout;

internal static class TextLayoutShortGroups
{
    private enum PlacementTier
    {
        Long,
        Terminal,
        Row,
    }

    internal static (double[] AlongShifts, int[] Order) BuildPlacementPlan(IReadOnlyList<TextLayoutSegment> segments, XYZ along, double width)
    {
        int count = segments.Count;
        var tiers = new PlacementTier[count];
        double[] shifts = new double[count];
        int[] order = new int[count];

        if (count == 0)
        {
            return (shifts, order);
        }

        double chainSpan = (segments[^1].Center - segments[0].Center).DotProduct(along);
        int polarity = chainSpan.CompareTo(0);
        if (polarity == 0)
        {
            polarity = 1;
        }

        for (int i = 0; i < count;)
        {
            if (segments[i].Length > width)
            {
                tiers[i] = PlacementTier.Long;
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
            bool atStart = start == 0;
            bool atEnd = i == count;
            PlacementTier tier = atStart != atEnd ? PlacementTier.Terminal : PlacementTier.Row;
            double averageLength = lengthSum / size;
            double module = Math.Min((width + averageLength) / 3, width);
            int terminalSign = atStart ? -polarity : polarity;

            for (int local = 0; local < size; local++)
            {
                int index = start + local;
                int spread = Math.Max(local, size - 1 - local);
                int sign = terminalSign;
                if (tier == PlacementTier.Row)
                {
                    int fromRun = (2 * local - (size - 1)).CompareTo(0);
                    int fromChain = (2 * index - (count - 1)).CompareTo(0);
                    int alongRun = fromRun != 0 ? fromRun : fromChain;
                    sign = polarity * alongRun;
                }

                tiers[index] = tier;
                shifts[index] = sign * spread * module;
            }
        }

        int written = 0;
        for (PlacementTier wanted = PlacementTier.Long; wanted <= PlacementTier.Row; wanted++)
        {
            for (int i = 0; i < count; i++)
            {
                if (tiers[i] == wanted)
                {
                    order[written++] = i;
                }
            }
        }

        return (shifts, order);
    }
}

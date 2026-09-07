using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LayoutShortGroups
{
    private enum SegmentPlacementKind
    {
        Long,
        Terminal,
        Row,
    }


    internal static (double[] AlongShifts, int[] Order) BuildPlacementPlan(IReadOnlyList<TextLayoutSegment> segments, XYZ along, double width)
    {
        SegmentPlacementKind[] kinds = AssignKinds(segments, width);
        double[] shifts = AssignAlongShifts(segments, kinds, along, width);
        int[] order = [.. Enumerable.Range(0, segments.Count).OrderBy(i => kinds[i]).ThenBy(i => i)];
        return (shifts, order);
    }


    private static SegmentPlacementKind[] AssignKinds(IReadOnlyList<TextLayoutSegment> segments, double width)
    {
        int count = segments.Count;
        int end = segments.Count - 1;

        var kinds = new SegmentPlacementKind[count];

        for (int idx = 0; idx < count; idx++)
        {
            if (segments[idx].Length > width)
            {
                // LONG сегмент
                kinds[idx] = SegmentPlacementKind.Long;
            }
            else if (count == 1 || (idx == 0 && idx == end))
            {
                // SHORT единственный сегмент
                kinds[idx] = SegmentPlacementKind.Terminal;
            }
            else if (idx == 0 && segments[idx + 1].Length > width)
            {
                // SHORT перед длинным
                kinds[idx] = SegmentPlacementKind.Terminal;
            }
            else if (idx == end && segments[idx - 1].Length > width)
            {
                // SHORT после длинного
                kinds[idx] = SegmentPlacementKind.Terminal;
            }
            else
            {
                kinds[idx] = SegmentPlacementKind.Row;
            }
        }

        return kinds;
    }


    private static double[] AssignAlongShifts(IReadOnlyList<TextLayoutSegment> segments, SegmentPlacementKind[] kinds, XYZ along, double width)
    {
        int count = segments.Count;
        double[] shifts = new double[count];
        double chainSpan = (segments[^1].Center - segments[0].Center).DotProduct(along);
        int polarity = chainSpan.CompareTo(0) == 0 ? 1 : chainSpan.CompareTo(0);

        for (int idx = 0; idx < count;)
        {
            SegmentPlacementKind kind = kinds[idx];

            if (kind == SegmentPlacementKind.Long)
            {
                idx++;
                continue;
            }

            int start = idx;
            double lengthSum = 0;

            while (idx < count && kinds[idx] == kind)
            {
                lengthSum += segments[idx].Length;
                idx++;
            }

            AssignRunAlongShifts(shifts, start, idx, lengthSum, count, polarity, kind, width);
        }

        return shifts;
    }


    private static void AssignRunAlongShifts(double[] shifts, int start, int idx, double lengthSum, int count, int polarity, SegmentPlacementKind kind, double width)
    {
        int size = idx - start;
        double averageLength = lengthSum / size;
        double module = Math.Min((width + averageLength) / 3, width);
        int terminalSign = start == 0 ? -polarity : polarity;

        for (int local = 0; local < size; local++)
        {
            int sign = terminalSign;
            int index = start + local;
            int spread = Math.Max(local, size - 1 - local);

            if (kind == SegmentPlacementKind.Row)
            {
                int fromRun = ((2 * local) - (size - 1)).CompareTo(0);
                int fromChain = ((2 * index) - (count - 1)).CompareTo(0);
                int alongRun = fromRun != 0 ? fromRun : fromChain;
                sign = polarity * alongRun;
            }

            shifts[index] = sign * spread * module;
        }
    }



}

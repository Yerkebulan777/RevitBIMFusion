using System.Linq;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services.TextLayout;

internal static class TextLayoutShortGroups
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
                // Если сегмент длиннее доступной ширины
                kinds[idx] = SegmentPlacementKind.Long;
            }
            else if (idx == 0 && segments[idx + 1].Length > width)
            {
                // Если первый сегмент и следующий длиннее доступной ширины
                kinds[idx] = SegmentPlacementKind.Terminal;
            }
            else if (idx == end && segments[idx - 1].Length > width)
            {
                // Если последний сегмент и предыдущий длиннее доступной ширины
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
        int polarity = chainSpan.CompareTo(0);
        if (polarity == 0)
        {
            polarity = 1;
        }

        for (int i = 0; i < count;)
        {
            if (kinds[i] == SegmentPlacementKind.Long)
            {
                i++;
                continue;
            }

            int start = i;
            SegmentPlacementKind kind = kinds[i];
            double lengthSum = 0;
            while (i < count && kinds[i] == kind)
            {
                lengthSum += segments[i].Length;
                i++;
            }

            int size = i - start;
            double averageLength = lengthSum / size;
            double module = Math.Min((width + averageLength) / 3, width);
            bool atStart = start == 0;
            int terminalSign = atStart ? -polarity : polarity;

            for (int local = 0; local < size; local++)
            {
                int index = start + local;
                int spread = Math.Max(local, size - 1 - local);
                int sign = terminalSign;
                if (kind == SegmentPlacementKind.Row)
                {
                    int fromRun = (2 * local - (size - 1)).CompareTo(0);
                    int fromChain = (2 * index - (count - 1)).CompareTo(0);
                    int alongRun = fromRun != 0 ? fromRun : fromChain;
                    sign = polarity * alongRun;
                }

                shifts[index] = sign * spread * module;
            }
        }

        return shifts;
    }
}

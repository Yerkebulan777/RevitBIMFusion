using AutoDimensionModule.Core;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class TextLayoutClassify
{
    internal static void Apply(TextLayoutContext ctx)
    {
        int count = ctx.Line.Segments.Count;
        if (count == 0)
        {
            return;
        }

        double chainCentre = ChainCentre(ctx);
        var plans = new SegmentPlan[count];
        for (int i = 0; i < count; i++)
        {
            TextLayoutSegment segment = ctx.Line.Segments[i];
            double width = ctx.WidthAt(i);
            plans[i] = new SegmentPlan(
                i,
                IsFit(segment, width, ctx.Epsilon),
                width,
                segment.Length,
                ctx.Frame.Project(segment.Center),
                i == 0 || i == count - 1,
                0,
                Module(ctx.Sizing.Width, segment.Length));
        }

        for (int i = 0; i < count;)
        {
            if (plans[i].IsFit)
            {
                i++;
                continue;
            }

            int start = i;
            int size = 0;
            while (i < count && !plans[i].IsFit)
            {
                size++;
                i++;
            }

            double runMid = (ctx.Frame.Project(ctx.Line.Segments[start].Center)
                + ctx.Frame.Project(ctx.Line.Segments[start + size - 1].Center)) / 2;
            double groupLength = 0;
            for (int local = 0; local < size; local++)
            {
                groupLength += plans[start + local].Length;
            }

            double module = Module(ctx.Sizing.Width, groupLength / size);
            for (int local = 0; local < size; local++)
            {
                int index = start + local;
                SegmentPlan plan = plans[index];
                double alongU = plan.AlongCenter;
                if (ctx.Options.RowAlongRule != RowAlongRule.SegmentCenter)
                {
                    bool edgeRanks = ctx.Options.RowAlongRule == RowAlongRule.EdgeRanks;
                    int rankFromEdge = Math.Min(local + 1, size - local);
                    int sign = AlongSign(
                        ctx.Frame.Project(ctx.Line.Segments[index].Center),
                        runMid,
                        edgeRanks ? chainCentre : runMid);
                    double origin = edgeRanks ? plan.AlongCenter : runMid;
                    alongU = origin + (sign * ((size - rankFromEdge) * module));
                }

                plans[index] = plan with
                {
                    AlongU = alongU,
                    Module = module,
                };
            }
        }

        ctx.Segments.AddRange(plans);
    }

    private static bool IsFit(TextLayoutSegment segment, double width, double epsilon) =>
        segment.Length >= width + (2 * epsilon);

    private static int AlongSign(double projection, double groupCentre, double chainCentre)
    {
        if (projection < groupCentre)
        {
            return -1;
        }

        if (projection > groupCentre)
        {
            return 1;
        }

        return projection < chainCentre ? -1 : 1;
    }

    private static double ChainCentre(TextLayoutContext ctx) =>
        (ctx.Frame.Project(ctx.Line.Segments[0].Center)
            + ctx.Frame.Project(ctx.Line.Segments[^1].Center)) / 2;

    private static double Module(double referenceWidth, double averageLength)
    {
        double module = (referenceWidth + averageLength) / 3;
        return Math.Min(module, referenceWidth);
    }
}

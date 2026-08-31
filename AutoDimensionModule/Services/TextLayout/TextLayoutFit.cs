using AutoDimensionModule.Core;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class TextLayoutFit
{
    internal static void ApplyAll(TextLayoutContext ctx)
    {
        for (int i = 0; i < ctx.Segments.Count; i++)
        {
            ApplySlot(ctx, i);
        }
    }

    internal static IReadOnlyList<TextLayoutDecision> ApplyOrder(
        TextLayoutContext ctx,
        IReadOnlyList<int> segmentOrder)
    {
        var placed = new List<TextLayoutDecision>();
        foreach (int index in segmentOrder)
        {
            if (ApplySlot(ctx, index) is { IsPlaced: true } decision)
            {
                placed.Add(decision);
            }
        }

        return placed;
    }

    private static TextLayoutDecision? ApplySlot(TextLayoutContext ctx, int index)
    {
        if (!ctx.Segments[index].IsFit)
        {
            return null;
        }

        if (TrySlot(ctx, index, out TextLayoutDecision decision))
        {
            ctx.Decisions[index] = decision;
            return decision;
        }

        if (ctx.Options.FitObstaclePolicy == FitObstaclePolicy.Reset)
        {
            ctx.Decisions[index] = decision;
        }

        return null;
    }

    private static bool TrySlot(TextLayoutContext ctx, int index, out TextLayoutDecision decision)
    {
        SegmentPlan segment = ctx.Segments[index];
        double halfWidth = segment.Width / 2;
        double left = segment.AlongCenter - (segment.Length / 2) + halfWidth + ctx.Epsilon;
        double right = segment.AlongCenter + (segment.Length / 2) - halfWidth - ctx.Epsilon;
        var slots = new List<FitSlot>();
        for (int k = 0; k < ctx.Options.FitSlots.Count; k++)
        {
            double u = segment.AlongCenter + (ctx.Options.FitSlots[k] * segment.Module);
            if (u >= left && u <= right)
            {
                slots.Add(new FitSlot(u, k));
            }
        }

        double center = segment.AlongCenter;
        slots.Sort((a, b) =>
        {
            int byDistance = Math.Abs(a.U - center).CompareTo(Math.Abs(b.U - center));
            return byDistance != 0 ? byDistance : a.Order.CompareTo(b.Order);
        });

        int attempts = 0;
        foreach (FitSlot slot in slots)
        {
            attempts++;
            XYZ position = ctx.World(segment.SegmentIndex, segment.AlongCenter, slot.U, 0);
            if (TextLayoutCollisions.TryCandidate(ctx, position, segment.Width, out TextOutline outline))
            {
                decision = TextLayoutDecision.Placed(segment.SegmentIndex, position, outline, false, attempts, 0);
                ctx.CollisionIndex.Add(outline.ToWorldBox());
                return true;
            }
        }

        decision = TextLayoutDecision.Missed(segment.SegmentIndex, attempts, 0);
        return false;
    }

    private readonly record struct FitSlot(double U, int Order);
}

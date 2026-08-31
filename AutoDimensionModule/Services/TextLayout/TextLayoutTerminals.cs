using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class TextLayoutTerminals
{
    internal static void Apply(TextLayoutContext ctx)
    {
        if (ctx.Options.TerminalAllowPerp)
        {
            return;
        }

        foreach (SegmentPlan segment in ctx.Segments)
        {
            if (!segment.IsTerminal || segment.IsFit)
            {
                continue;
            }

            XYZ position = ctx.World(segment.SegmentIndex, segment.AlongCenter, segment.AlongU, 0);
            if (TextLayoutCollisions.TryCandidate(ctx, position, segment.Width, out TextOutline outline))
            {
                ctx.Decisions[segment.SegmentIndex] = TextLayoutDecision.Placed(
                    segment.SegmentIndex, position, outline, false, 1, 0);
                ctx.CollisionIndex.Add(outline.ToWorldBox());
            }
        }
    }
}

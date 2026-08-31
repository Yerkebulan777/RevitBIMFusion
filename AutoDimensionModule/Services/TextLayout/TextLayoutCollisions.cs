using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class TextLayoutCollisions
{
    internal static bool TryCandidate(TextLayoutContext ctx, XYZ position, double width, out TextOutline outline)
    {
        outline = new TextOutline(position, ctx.Frame.Along, width, ctx.Height);
        return !ctx.CollisionIndex.AnyIntersects(outline.ToWorldBox());
    }

    internal static bool LeaderIsFree(TextLayoutContext ctx, int segmentIndex, XYZ textPosition)
    {
        if (!TryLeaderOrigin(ctx, segmentIndex, textPosition, out XYZ origin))
        {
            return true;
        }

        foreach (PlanarSegment existing in ctx.Leaders)
        {
            if (PlanarMath.SegmentsProperlyIntersect(
                origin,
                textPosition,
                existing.Start,
                existing.End,
                1e-9))
            {
                return false;
            }
        }

        return true;
    }

    internal static void TrackLeader(TextLayoutContext ctx, int segmentIndex, XYZ textPosition)
    {
        if (TryLeaderOrigin(ctx, segmentIndex, textPosition, out XYZ origin))
        {
            ctx.Leaders.Add(new PlanarSegment(origin, textPosition));
        }
    }

    private static bool TryLeaderOrigin(
        TextLayoutContext ctx,
        int segmentIndex,
        XYZ textPosition,
        out XYZ origin)
    {
        origin = ctx.Line.Segments[segmentIndex].Center;
        return origin.DistanceTo(textPosition) > 1e-9;
    }
}

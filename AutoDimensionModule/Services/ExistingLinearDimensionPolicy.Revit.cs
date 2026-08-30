using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Revit-часть disposition: Facts (в т.ч. IsLocked у цепочек) + outlines; Decide — в Policy.cs.
internal static partial class ExistingLinearDimensionPolicy
{
    internal static ExistingLinearDimensionDisposition Resolve(Dimension dimension) =>
        Decide(ReadFacts(dimension));

    internal static ExistingLinearDimensionFacts ReadFacts(Dimension dimension)
    {
        bool linear = dimension.DimensionType.StyleType == DimensionStyleType.Linear;
        bool locked = linear && TryReadLocked(dimension);
        (int gridReferences, int otherReferences) = linear && !locked
            ? CountReferences(dimension)
            : (0, 0);
        return new ExistingLinearDimensionFacts(
            linear,
            locked,
            gridReferences,
            otherReferences,
            dimension.GroupId != ElementId.InvalidElementId);
    }

    internal static void CollectLockedOutlines(
        Dimension dimension,
        TextOutlineSizing sizing,
        List<TextOutline> outlines)
    {
        TopologyPoint along = dimension.Curve is Line curve
            ? TopologyXyz.ToTopologyPoint(curve.Direction)
            : new TopologyPoint(1, 0);
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
            {
                outlines.Add(CreateLockedOutline(dimension.Curve, position, along, sizing));
            }
        }

        if (!anySegment && DimensionTextPositions.TryRead(dimension, segment: null, out XYZ whole))
        {
            outlines.Add(CreateLockedOutline(dimension.Curve, whole, along, sizing));
        }
    }

    private static (int Grid, int Other) CountReferences(Dimension dimension)
    {
        int grid = 0;
        int other = 0;
        Document doc = dimension.Document;
        foreach (Reference reference in dimension.References)
        {
            if (reference is null)
            {
                continue;
            }

            if (doc.GetElement(reference.ElementId) is Grid)
            {
                grid++;
            }
            else
            {
                other++;
            }
        }

        return (grid, other);
    }

    // WHY: у цепочки getter IsLocked бросает InvalidOperationException — API не отдаёт lock;
    // false, чтобы повторный запуск удалил прошлые цепочки.
    private static bool TryReadLocked(Dimension dimension)
    {
        try
        {
            return dimension.IsLocked;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    private static TextOutline CreateLockedOutline(Curve curve, XYZ position, TopologyPoint along, TextOutlineSizing sizing)
    {
        TopologyPoint canonicalAlong = Canonical(along);
        TopologyPoint point = TopologyXyz.ToTopologyPoint(position);
        if (DimensionTextPositions.IsPointOnCurve(curve, position))
        {
            TopologyPoint up = new(-canonicalAlong.Y, canonicalAlong.X);
            TopologyPoint center = point + (up * ((sizing.Height / 2) + sizing.Clearance));
            return new TextOutline(center, canonicalAlong, sizing.Width, sizing.Height);
        }

        return new TextOutline(point, canonicalAlong, sizing.Width, sizing.Height);
    }

    private static TopologyPoint Canonical(TopologyPoint along)
    {
        TopologyPoint unit = along.IsZeroLength() ? new TopologyPoint(1, 0) : along.Normalize();
        return unit.X < 0 || (Math.Abs(unit.X) < 1e-9 && unit.Y < 0) ? unit.Negate() : unit;
    }
}

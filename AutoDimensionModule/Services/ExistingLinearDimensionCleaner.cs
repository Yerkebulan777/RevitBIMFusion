using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class ExistingLinearDimensionCleaner
{
    internal static List<TextOutline> Apply(View view, TextOutlineSizing sizing)
    {
        var lockedOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        foreach (Dimension dimension in new FilteredElementCollector(view.Document, view.Id)
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>())
        {
            ApplyTo(dimension, sizing, lockedOutlines, deleteIds);
        }

        if (deleteIds.Count > 0)
        {
            _ = view.Document.Delete(deleteIds);
        }

        return lockedOutlines;
    }

    private static void ApplyTo(Dimension dimension, TextOutlineSizing sizing, List<TextOutline> lockedOutlines, List<ElementId> deleteIds)
    {
        bool linear = dimension.DimensionType.StyleType == DimensionStyleType.Linear;
        bool locked = linear && TryReadLocked(dimension);
        (int gridReferences, int otherReferences) = linear && !locked
            ? CountReferences(dimension)
            : (0, 0);
        ExistingLinearDimensionDisposition disposition = ExistingLinearDimensionPolicy.Decide(
            new ExistingLinearDimensionFacts(linear, locked, gridReferences, otherReferences, dimension.GroupId != ElementId.InvalidElementId));

        if (disposition == ExistingLinearDimensionDisposition.CollectOutlines)
        {
            AddLockedOutlines(dimension, sizing, lockedOutlines);
            return;
        }

        if (disposition == ExistingLinearDimensionDisposition.Delete)
        {
            deleteIds.Add(dimension.Id);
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

    // WHY: у цепочки getter IsLocked бросает InvalidOperationException — API не отдаёт lock; false, чтобы повторный запуск удалил прошлые цепочки.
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

    private static void AddLockedOutlines(Dimension dimension, TextOutlineSizing sizing, List<TextOutline> outlines)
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

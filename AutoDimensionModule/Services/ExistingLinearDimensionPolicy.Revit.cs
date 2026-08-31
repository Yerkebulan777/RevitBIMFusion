using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Revit-часть disposition: Facts (в т.ч. IsLocked у цепочек) + outlines + Apply на виде; Decide — в Policy.cs.
internal static partial class ExistingLinearDimensionPolicy
{
    internal static List<TextOutline> Apply(View view, TextOutlineSizing sizing, double cutZ)
    {
        var lockedOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        foreach (Dimension dimension in new FilteredElementCollector(view.Document, view.Id)
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>())
        {
            ExistingLinearDimensionDisposition disposition = Decide(ReadFacts(dimension));
            if (disposition == ExistingLinearDimensionDisposition.CollectOutlines)
            {
                CollectLockedOutlines(dimension, sizing, lockedOutlines, cutZ);
                continue;
            }

            if (disposition == ExistingLinearDimensionDisposition.Delete)
            {
                deleteIds.Add(dimension.Id);
            }
        }

        if (deleteIds.Count > 0)
        {
            _ = view.Document.Delete(deleteIds);
        }

        return lockedOutlines;
    }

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
        List<TextOutline> outlines,
        double cutZ)
    {
        XYZ along = dimension.Curve is Line curve ? new XYZ(curve.Direction.X, curve.Direction.Y, 0) : XYZ.BasisX;
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
            {
                TextOutline outline = CreateLockedOutline(dimension.Curve, position, along, sizing, cutZ);
                outlines.Add(outline);
            }
        }

        if (!anySegment && DimensionTextPositions.TryRead(dimension, segment: null, out XYZ whole))
        {
            TextOutline outline = CreateLockedOutline(dimension.Curve, whole, along, sizing, cutZ);
            outlines.Add(outline);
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

    private static TextOutline CreateLockedOutline(Curve curve, XYZ position, XYZ along, TextOutlineSizing sizing, double cutZ)
    {
        XYZ canonicalAlong = Canonical(along);
        XYZ point = new(position.X, position.Y, cutZ);
        if (DimensionTextPositions.IsPointOnCurve(curve, position))
        {
            XYZ up = XYZ.BasisZ.CrossProduct(canonicalAlong);
            XYZ center = point + (up * ((sizing.Height / 2) + sizing.Clearance));
            return new TextOutline(center, canonicalAlong, sizing.Width, sizing.Height);
        }

        return new TextOutline(point, canonicalAlong, sizing.Width, sizing.Height);
    }

    private static XYZ Canonical(XYZ along)
    {
        XYZ unit = along.IsZeroLength() ? XYZ.BasisX : along.Normalize();
        return unit.X < 0 || (Math.Abs(unit.X) < 1e-9 && unit.Y < 0) ? unit.Negate() : unit;
    }
}

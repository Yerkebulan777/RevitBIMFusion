using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class ExistingLinearDimensionPolicy
{
    internal static List<TextOutline> Apply(View view, DimensionTextWidthMeasurer textWidthMeasurer)
    {
        var keptOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        foreach (Dimension dimension in new FilteredElementCollector(view.Document, view.Id)
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>())
        {
            if (dimension.DimensionType.StyleType != DimensionStyleType.Linear)
            {
                continue;
            }

            if (TryReadLocked(dimension) || HasMoreGridReferences(dimension))
            {
                CollectOutlines(dimension, textWidthMeasurer, keptOutlines);
                continue;
            }

            deleteIds.Add(dimension.Id);
        }

        _ = view.Document.Delete(deleteIds);
        return keptOutlines;
    }

    private static void CollectOutlines(
        Dimension dimension,
        DimensionTextWidthMeasurer textWidthMeasurer,
        List<TextOutline> outlines)
    {
        XYZ along = dimension.Curve is Line curve ? new XYZ(curve.Direction.X, curve.Direction.Y, 0) : XYZ.BasisX;
        XYZ outlineAlong = along.IsZeroLength() ? XYZ.BasisX : VectorHelper.CanonicalGridDirection(along);
        DimensionTextGlyphMetrics glyphMetrics = textWidthMeasurer.ResolveGlyphMetrics(dimension);
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
            {
                XYZ point = new(position.X, position.Y, PlanDimensionSettings.CutZ);
                outlines.Add(glyphMetrics.CreateProxyOutline(point, outlineAlong));
            }
        }

        if (!anySegment && DimensionTextPositions.TryRead(dimension, segment: null, out XYZ whole))
        {
            XYZ point = new(whole.X, whole.Y, PlanDimensionSettings.CutZ);
            outlines.Add(glyphMetrics.CreateProxyOutline(point, outlineAlong));
        }
    }

    private static bool HasMoreGridReferences(Dimension dimension)
    {
        int grid = 0;
        int other = 0;
        Document doc = dimension.Document;
        foreach (Reference reference in dimension.References)
        {
            if (doc.GetElement(reference.ElementId) is Grid)
            {
                grid++;
            }
            else
            {
                other++;
            }
        }

        return grid > other;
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
}

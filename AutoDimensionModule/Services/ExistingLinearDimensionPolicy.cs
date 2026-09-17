using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using Nice3point.Revit.Extensions;

namespace AutoDimensionModule.Services;

internal static class ExistingLinearDimensionPolicy
{
    internal static List<TextOutline> Apply(View view)
    {
        var keptOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        var metrics = new Dictionary<ElementId, TextGlyphMetrics>();
        using FilteredElementCollector collector = view.Document.CollectElements(view.Id);
        foreach (Dimension dimension in collector
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>()
                     .Where(dimension => dimension.DimensionType.StyleType == DimensionStyleType.Linear))
        {
            if (TryReadLocked(dimension) || HasMoreGridReferences(dimension))
            {
                CollectOutlines(dimension, view.Scale, metrics, keptOutlines);
                continue;
            }

            deleteIds.Add(dimension.Id);
        }

        _ = view.Document.Delete(deleteIds);
        return keptOutlines;
    }

    private static void CollectOutlines(Dimension dimension, int viewScale, Dictionary<ElementId, TextGlyphMetrics> metrics, List<TextOutline> outlines)
    {
        XYZ along = dimension.Curve is Line curve ? new XYZ(curve.Direction.X, curve.Direction.Y, 0) : XYZ.BasisX;
        XYZ outlineAlong = VectorHelper.CanonicalPlanAxis(along);
        TextGlyphMetrics glyphMetrics = Resolve(dimension, viewScale, metrics);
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

        // WHY: путь выноски locked-цепочки API не отдаёт (HasLeader/полка на цепочке не подтверждены).
        // В окружение входят только proxy-box; вымышленный elbow не строить.
    }

    private static TextGlyphMetrics Resolve(Dimension dimension, int viewScale, Dictionary<ElementId, TextGlyphMetrics> metrics)
    {
        DimensionType type = dimension.DimensionType;
        if (metrics.TryGetValue(type.Id, out TextGlyphMetrics cached))
        {
            return cached;
        }

        TextGlyphMetrics glyph = FromType(type, viewScale);
        metrics.Add(type.Id, glyph);
        return glyph;
    }

    private static TextGlyphMetrics FromType(DimensionType dimensionType, int viewScale)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        Parameter offsetParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)
            ?? throw new InvalidOperationException($"Не читается TEXT_DIST_TO_LINE у типа размера «{dimensionType.Name}».");
        double textOffset = offsetParameter.AsDouble() * viewScale;
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, viewScale);
            return new TextGlyphMetrics(metrics.ProxyWidth, metrics.ProxyHeight, metrics.BottomOffset) { TextOffset = textOffset };
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{dimensionType.Name}».");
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

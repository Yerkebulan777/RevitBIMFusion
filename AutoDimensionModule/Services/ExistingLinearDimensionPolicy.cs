using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class ExistingLinearDimensionPolicy
{
    // Метка в «Комментариях» созданного размера: так прошлый прогон отличим от чужих размеров вида.
    private const string Marker = "AUTODIM";

    internal static void Mark(Dimension dimension)
        => dimension.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(Marker);

    // Размеры, которые Apply удалит, хотя AUTODIM их не создавал (ручные или прошлых версий без метки).
    internal static int CountForeign(View view)
        => LinearDimensions(view).Count(static dimension => !IsKept(dimension) && !IsMarked(dimension));

    private static bool IsMarked(Dimension dimension)
        => dimension.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() == Marker;

    private static bool IsKept(Dimension dimension) => TryReadLocked(dimension) || HasMoreGridReferences(dimension);

    internal static List<TextOutline> Apply(View view, double cutZ)
    {
        var keptOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        var metrics = new DimensionTextMetrics(view.Scale);
        foreach (Dimension dimension in LinearDimensions(view))
        {
            if (IsKept(dimension))
            {
                CollectOutlines(dimension, cutZ, metrics, keptOutlines);
                continue;
            }

            deleteIds.Add(dimension.Id);
        }

        _ = view.Document.Delete(deleteIds);
        return keptOutlines;
    }

    // WHY: сборщик вида не возвращает скрытую категорию «Размеры», и размеры прошлого прогона остались бы под новыми.
    // На зависимом виде размеры основного вида тоже видны, их прежний сборщик возвращал.
    private static List<Dimension> LinearDimensions(View view)
    {
        Document doc = view.Document;
        List<View> owners = [view];
        if (view.GetPrimaryViewId() is { } primaryId && primaryId != ElementId.InvalidElementId && doc.GetElement(primaryId) is View primary)
        {
            owners.Add(primary);
        }

        var dimensions = new List<Dimension>();
        foreach (View owner in owners)
        {
            using FilteredElementCollector collector = doc.CollectOwnedByView(owner);
            dimensions.AddRange(collector
                .OfClass(typeof(Dimension))
                .Cast<Dimension>()
                .Where(static dimension => dimension.DimensionType.StyleType == DimensionStyleType.Linear));
        }

        return dimensions;
    }

    private static void CollectOutlines(Dimension dimension, double cutZ, DimensionTextMetrics metrics, List<TextOutline> outlines)
    {
        XYZ along = dimension.Curve is Line curve ? new XYZ(curve.Direction.X, curve.Direction.Y, 0) : XYZ.BasisX;
        XYZ outlineAlong = VectorHelper.CanonicalPlanAxis(along);
        LabelMetrics glyphMetrics = metrics.Get(dimension.DimensionType);
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            AddOutline(segment);
        }

        if (!anySegment)
        {
            AddOutline(segment: null);
        }

        void AddOutline(DimensionSegment? segment)
        {
            if (!DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
            {
                return;
            }

            VisibleText text = DimensionTextPositions.ReadVisibleText(dimension, segment);
            if (text.IsEmpty)
            {
                return;
            }

            XYZ point = new(position.X, position.Y, cutZ);
            outlines.Add(glyphMetrics.ForText(text).CreateProxyOutline(point, outlineAlong) with { DimensionId = dimension.Id });
        }

        // WHY: путь выноски locked-цепочки API не отдаёт (HasLeader/полка на цепочке не подтверждены).
        // В окружение входят только proxy-box; вымышленный elbow не строить.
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

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using CommonUtils.Logging;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class ExistingLinearDimensionPolicy
{
    // Метка созданного размера — Extensible Storage: у размеров нет «Комментариев» (параметр null, метка не писалась).
    private static readonly Guid MarkSchemaId = new("6F1C2B7E-3A54-4D8E-9C1A-8E2F4B0D7A31");
    private const string MarkField = "Version";

    internal static void Mark(Dimension dimension)
    {
        try
        {
            var entity = new Entity(MarkSchema());
            entity.Set(MarkField, 1);
            dimension.SetEntity(entity);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            // Без метки размер лишь попадёт в «чужие» при следующем Run; создание размеров не прерываем.
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(ExistingLinearDimensionPolicy), $"Метка AUTODIM не записана на размер {dimension.Id}: {ex.Message}", null);
        }
    }

    // Размеры, которые Apply удалит, хотя AUTODIM их не создавал (ручные или прошлых версий без метки).
    internal static int CountForeign(View view)
        => LinearDimensions(view).Count(static dimension => !IsMarked(dimension) && !IsKept(dimension));

    private static bool IsMarked(Dimension dimension)
        => Schema.Lookup(MarkSchemaId) is { } schema && dimension.GetEntity(schema).IsValid();

    private static bool IsKept(Dimension dimension)
    {
        if (IsMarked(dimension))
        {
            return false;
        }

        (int grid, int other) = CountReferences(dimension);
        return ExistingDimensionRule.IsKept(marked: false, TryReadLocked(dimension), grid, other);
    }

    private static Schema MarkSchema()
    {
        if (Schema.Lookup(MarkSchemaId) is { } schema)
        {
            return schema;
        }

        var builder = new SchemaBuilder(MarkSchemaId);
        builder.SetSchemaName("RevitBIMFusionAutoDim");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(MarkField, typeof(int));
        return builder.Finish();
    }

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
                .Where(dimension => dimension.DimensionType.StyleType == DimensionStyleType.Linear
                    && (owner.Id == view.Id || InCrop(dimension, view))));
        }

        return dimensions;
    }

    // Размеры зависимых видов принадлежат основному: берём только свой участок, иначе Run стирает соседние.
    // shortcut: прямоугольник рамки (+ отступы рамки аннотаций), не её контур; при фигурной рамке — проверять по GetCropShape.
    private static bool InCrop(Dimension dimension, View view)
    {
        if (!view.CropBoxActive)
        {
            return true;
        }

        BoundingBoxXYZ crop = view.CropBox;
        XYZ min = crop.Min;
        XYZ max = crop.Max;
        if (view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.AsInteger() == 1)
        {
            ViewCropRegionShapeManager shape = view.GetCropRegionShapeManager();
            min -= new XYZ(shape.LeftAnnotationCropOffset, shape.BottomAnnotationCropOffset, 0);
            max += new XYZ(shape.RightAnnotationCropOffset, shape.TopAnnotationCropOffset, 0);
        }

        XYZ local = crop.Transform.Inverse.OfPoint(Middle(dimension));
        return local.X >= min.X && local.X <= max.X && local.Y >= min.Y && local.Y <= max.Y;
    }

    private static XYZ Middle(Dimension dimension)
    {
        DimensionSegmentArray segments = dimension.Segments;
        return segments.Size == 0
            ? dimension.Origin
            : (segments.get_Item(0).Origin + segments.get_Item(segments.Size - 1).Origin) / 2;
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

    private static (int Grid, int Other) CountReferences(Dimension dimension)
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
}

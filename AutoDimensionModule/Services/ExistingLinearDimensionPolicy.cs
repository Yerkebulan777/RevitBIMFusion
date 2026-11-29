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
    private static readonly Guid MarkSchemaId = new("6F1C2B7E-3A54-4D8E-9C1A-8E2F4B0D7A31");
    private const string MarkField = "Version";

    internal static void MarkAsAutoDimension(Dimension dimension)
    {
        try
        {
            var entity = new Entity(GetOrCreateMarkSchema());
            entity.Set(MarkField, 1);
            dimension.SetEntity(entity);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(ExistingLinearDimensionPolicy), $"AUTODIM mark not written on dimension {dimension.Id}: {ex.Message}", null);
        }
    }

    internal static int CountReplaceableForeignDimensions(View view)
        => CollectLinearDimensions(view).Count(static dimension => !IsMarked(dimension) && !IsKept(dimension));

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

    private static Schema GetOrCreateMarkSchema()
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

    /// <summary>Только размеры, которыми владеет сам вид (без primary view зависимого вида). Только чтение.</summary>
    internal static List<Dimension> CollectOwnedLinearDimensions(View view)
        => [.. EnumerateOwnedLinearDimensions(view)];

    internal static List<TextOutline> DeleteReplaceableDimensions(View view, double cutZ)
    {
        var keptOutlines = new List<TextOutline>();
        var deleteIds = new List<ElementId>();
        var metrics = new DimensionTextMetrics(view.Scale);
        foreach (Dimension dimension in CollectLinearDimensions(view))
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

    internal static List<TextOutline> CollectExistingOutlines(View view, double cutZ)
    {
        var outlines = new List<TextOutline>();
        var metrics = new DimensionTextMetrics(view.Scale);
        foreach (Dimension dimension in CollectLinearDimensions(view))
        {
            CollectOutlines(dimension, cutZ, metrics, outlines);
        }

        return outlines;
    }

    internal static bool TryCollectReferencePairs(View view, out DimensionReferencePairs pairs, out int count)
    {
        pairs = new DimensionReferencePairs();
        List<Dimension> dimensions = CollectLinearDimensions(view);
        count = dimensions.Count;
        foreach (Dimension dimension in dimensions)
        {
            try
            {
                string[] references = [.. dimension.References.Cast<Reference>().Select(reference => ReferenceKey(view.Document, reference))];
                if (references.Length < 2)
                {
                    return false;
                }

                pairs.Add(references);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(ExistingLinearDimensionPolicy),
                    $"Cannot read references of existing dimension {dimension.Id}: {ex.Message}", null);
                return false;
            }
        }

        return true;
    }

    internal static string ReferenceKey(Document doc, Reference reference)
        => doc.GetElement(reference.ElementId) is Grid
            ? "grid:" + ElementIdHelper.GetRaw(reference.ElementId)
            : reference.ConvertToStableRepresentation(doc);

    internal static List<PlanWallAxes.Axis> CollectDimensionAxes(View view)
    {
        var axes = new List<PlanWallAxes.Axis>();
        foreach (Dimension dimension in CollectLinearDimensions(view))
        {
            // Axes only keep new text off retained lines; a zero-length or unreadable one has nothing to avoid.
            if (DimensionCopySourceReader.ReadPlainLine(dimension) is not { } line)
            {
                LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(ExistingLinearDimensionPolicy),
                    $"Retained dimension {dimension.Id}: line not readable, skipped as text obstacle.", null);
                continue;
            }

            axes.Add(new(line.Start, line.Direction, line.Length, 0));
        }

        return axes;
    }

    private static List<Dimension> CollectLinearDimensions(View view)
    {
        ElementId primaryId = view.GetPrimaryViewId();
        View? primary = primaryId is not null && primaryId != ElementId.InvalidElementId
            ? view.Document.GetElement(primaryId) as View
            : null;

        List<Dimension> dimensions = CollectOwnedLinearDimensions(view);
        if (primary is not null)
        {
            var primaryDimensions = EnumerateOwnedLinearDimensions(primary);
            dimensions.AddRange(primaryDimensions.Where(dimension => primary.Id == view.Id || IsInsideCrop(dimension, view)));
        }

        return dimensions;
    }

    private static IEnumerable<Dimension> EnumerateOwnedLinearDimensions(View view)
    {
        using FilteredElementCollector collector = view.Document.CollectOwnedByView(view);
        var dimensions = collector.OfClass(typeof(Dimension))
            .Cast<Dimension>()
            .Where(static dimension => dimension.DimensionType.StyleType == DimensionStyleType.Linear);
        foreach (Dimension dimension in dimensions)
        {
            yield return dimension;
        }
    }

    private static bool IsInsideCrop(Dimension dimension, View view)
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

        XYZ local = crop.Transform.Inverse.OfPoint(GetDimensionMidpoint(dimension));
        return local.X >= min.X && local.X <= max.X && local.Y >= min.Y && local.Y <= max.Y;
    }

    private static XYZ GetDimensionMidpoint(Dimension dimension)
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
        LabelMetrics glyphMetrics = metrics.GetForType(dimension.DimensionType);
        DimensionSegmentArray segments = dimension.Segments;
        if (segments.Size == 0)
        {
            AddOutline(segment: null);
        }

        foreach (DimensionSegment segment in segments)
        {
            AddOutline(segment);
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
            outlines.Add(glyphMetrics.WithVisibleTextWidth(text).CreateProxyOutline(point, outlineAlong) with { DimensionId = dimension.Id });
        }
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

    private static bool TryReadLocked(Dimension dimension)
    {
        try
        {
            // Dimension.IsLocked throws on a multi-segment chain; each segment carries its own lock.
            return dimension.NumberOfSegments > 1
                ? dimension.Segments.Cast<DimensionSegment>().Any(static segment => segment.IsLocked)
                : dimension.IsLocked;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }
}

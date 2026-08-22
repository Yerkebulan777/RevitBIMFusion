using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
internal static class PlanLineDimensioner
{
    internal const string DimensionTypeName = "RevitBIMFusion DIM";

    internal static DimensionType? EnsureType(Document doc, ILogger? logger)
    {
        DimensionType? existing = DimensionHelper.GetLinearDimensionTypes(doc)
            .FirstOrDefault(type => type.Name == DimensionTypeName);
        if (existing is not null)
        {
            return existing;
        }

        DimensionType? source = DimensionHelper.GetDefaultLinearDimensionType(doc);
        if (source is null)
        {
            logger?.LogWarning("dimensions: no linear DimensionType in document");
            return null;
        }

        return source.Duplicate(DimensionTypeName) as DimensionType;
    }

    internal static void RemovePrevious(Document doc, View view, DimensionType dimensionType, ILogger? logger)
    {
        List<ElementId> ids =
        [
            .. new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Dimension))
                .WhereElementIsNotElementType()
                .Where(element => element.GetTypeId() == dimensionType.Id)
                .Select(element => element.Id),
        ];
        if (ids.Count == 0)
        {
            return;
        }

        _ = doc.Delete(ids);
        logger?.LogDebug("dimensions: removed previous {Count}", ids.Count);
    }

    internal static bool TryCreate(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        DimensionType dimensionType,
        ILogger? logger)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            return false;
        }

        var references = new List<Reference>();
        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        XYZ lineDirection = line.Direction;

        foreach (long rawId in elementIds)
        {
            if (rawId == 0)
            {
                continue;
            }

            Element? element = view.Document.GetElement(TopologyXyz.CreateElementId(rawId));
            if (element is null)
            {
                continue;
            }

            AppendWitnesses(element, view, lineDirection, options, references);
        }

        if (references.Count < 2)
        {
            return false;
        }

        return DimensionHelper.CreateDimension(view, line, references, dimensionType, offset: null, logger) is not null;
    }

    private static void AppendWitnesses(
        Element element,
        View view,
        XYZ lineDirection,
        Options options,
        List<Reference> references)
    {
        if (element is Wall wall)
        {
            if (BoundaryWeightResolver.IsCurtain(wall))
            {
                return;
            }

            if (wall.Location is not LocationCurve { Curve: Line locationLine })
            {
                AppendAll(DimensionHelper.GetWallFaceReferences(wall, lineDirection, options), references);
                return;
            }

            LineDimensionWitnessKind kind = LineDimensionWitness.Classify(
                TopologyXyz.ToTopologyPoint(lineDirection),
                TopologyXyz.ToTopologyPoint(locationLine.Direction));
            if (kind == LineDimensionWitnessKind.Along)
            {
                AppendAll(DimensionHelper.GetWallCutEdgeReferences(wall, view, lineDirection), references);
            }
            else if (kind == LineDimensionWitnessKind.Crossing)
            {
                AppendAll(DimensionHelper.GetWallFaceReferences(wall, lineDirection, options), references);
            }

            return;
        }

        if (element is FamilyInstance instance
            && instance.Category is not null
            && instance.Category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns))
        {
            AppendAll(DimensionHelper.GetColumnFaceReferences(instance, lineDirection, options), references);
        }
    }

    private static void AppendAll(ReferenceArray source, List<Reference> target) =>
        target.AddRange(source.OfType<Reference>());
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
internal static class PlanLineDimensioner
{
    // Прежний автосозданный тип: размеры с него снимаем при повторном запуске, сам тип не создаём.
    internal const string LegacyDimensionTypeName = "RevitBIMFusion DIM";

    private static readonly double _lineOverhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);

    internal static void RemovePrevious(Document doc, View view, IReadOnlyList<DimensionType> types, ILogger? logger)
    {
        HashSet<ElementId> typeIds = [.. types.Select(type => type.Id)];
        DimensionType? legacy = DimensionHelper.GetLinearDimensionTypes(doc)
            .FirstOrDefault(type => type.Name == LegacyDimensionTypeName);
        if (legacy is not null)
        {
            _ = typeIds.Add(legacy.Id);
        }

        if (typeIds.Count == 0)
        {
            return;
        }

        List<ElementId> ids =
        [
            .. new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Dimension))
                .WhereElementIsNotElementType()
                .Where(element => typeIds.Contains(element.GetTypeId()))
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

        Line dimensionLine = WithOverhang(line);

        var references = new List<Reference>();
        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };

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

            AppendWitnesses(element, view, line, options, references);
        }

        return references.Count >= 2 && DimensionHelper.CreateDimension(view, dimensionLine, references, dimensionType, offset: null, logger) is not null;
    }

    private static void AppendWitnesses(
        Element element,
        View view,
        Line line,
        Options options,
        List<Reference> references)
    {
        XYZ lineDirection = line.Direction;
        if (element is Wall wall)
        {
            if (BoundaryWeightResolver.IsCurtain(wall))
            {
                return;
            }

            if (wall.Location is not LocationCurve { Curve: Line locationLine })
            {
                AppendAll(DimensionHelper.GetWallFaceReferences(wall, lineDirection, line, options), references);
                return;
            }

            LineDimensionWitnessKind kind = LineDimensionWitness.Classify(
                TopologyXyz.ToTopologyPoint(lineDirection),
                TopologyXyz.ToTopologyPoint(locationLine.Direction));
            if (kind == LineDimensionWitnessKind.Along)
            {
                AppendAll(DimensionHelper.GetWallCutEdgeReferences(wall, view, line), references);
            }
            else if (kind == LineDimensionWitnessKind.Crossing)
            {
                XYZ wallPerp = XYZ.BasisZ.CrossProduct(locationLine.Direction);
                if (!wallPerp.IsZeroLength())
                {
                    AppendAll(DimensionHelper.GetWallFaceReferences(wall, wallPerp, line, options), references);
                }
            }

            return;
        }

        if (element is FamilyInstance instance
            && instance.Category is not null
            && instance.Category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns)
            && AxisAlongLine(instance, lineDirection) is { } columnAxis)
        {
            AppendAll(DimensionHelper.GetColumnFaceReferences(instance, columnAxis, options), references);
        }
    }

    // Угол линии vs оси колонны — VectorHelper / AlmostEqualTolerance (Classify). В GetColumnFaces уходит ось инстанса, не линия.
    private static XYZ? AxisAlongLine(FamilyInstance column, XYZ lineDirection)
    {
        var line = TopologyXyz.ToTopologyPoint(lineDirection);
        XYZ hand = column.HandOrientation;
        if (LineDimensionWitness.Classify(line, TopologyXyz.ToTopologyPoint(hand)) == LineDimensionWitnessKind.Along)
        {
            return hand;
        }

        XYZ facing = column.FacingOrientation;
        return LineDimensionWitness.Classify(line, TopologyXyz.ToTopologyPoint(facing)) == LineDimensionWitnessKind.Along
            ? facing
            : null;
    }

    private static Line WithOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (TopologyPoint start, TopologyPoint end) = DimensionLineOverhang.Extend(TopologyXyz.ToTopologyPoint(startPoint), TopologyXyz.ToTopologyPoint(endPoint), _lineOverhangFt);
        return Line.CreateBound(TopologyXyz.ToXyz(start, startPoint.Z), TopologyXyz.ToXyz(end, endPoint.Z));
    }

    private static void AppendAll(ReferenceArray source, List<Reference> target) =>
        target.AddRange(source.OfType<Reference>());
}

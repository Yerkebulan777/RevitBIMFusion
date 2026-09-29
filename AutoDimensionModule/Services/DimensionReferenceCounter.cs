using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Число references — плотность считает DimensionReferenceDensity.PerMetre. Сколько references получит размер линии:
// те же грани, что уйдут в NewDimension.
internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache)
{
    // Счёт пары Встречные: WallGap, references и площадь линии.
    internal DimLineScore ScoreOf(DimLine line) => line.ScoreOf(Count(line));

    internal int Count(DimLine line)
        => line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry
            ? PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache).Count
            : 0;
}

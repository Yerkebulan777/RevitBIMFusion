using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Те же грани, что уйдут в NewDimension.
internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache)
{
    internal DimLineScore ScoreOf(DimLine line) => line.ScoreOf(Faces(line).Count);

    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line)
        => line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry
            ? PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache)
            : [];
}

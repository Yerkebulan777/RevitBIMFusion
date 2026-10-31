using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterSlabOutline
{
    internal readonly record struct Slab(long Id, IReadOnlyList<(XYZ Start, XYZ End)> Edges);

    // Thick large floors hosted on the plan's level; their top-face outer loop marks the building outline.
    internal static IReadOnlyList<Slab> Collect(ViewPlan view, double cutZ)
    {
        if (view.GenLevel is not Level level)
        {
            return [];
        }

        double minThickness = UnitManager.MmToFoot(DimensionThresholds.PerimeterSlabMinThicknessMm);
        var slabs = new List<Slab>();
        using FilteredElementCollector collector = view.Document.CollectElements();
        foreach (Floor floor in collector.OfClass(typeof(Floor)).Cast<Floor>())
        {
            double thickness = floor.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0;
            double area = floor.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0;
            // An offset slab hosted on this level but above the cut plane is not this storey's floor.
            if (floor.LevelId != level.Id
                || thickness <= minThickness
                || UnitManager.FootSqToMeterSq(area) < DimensionThresholds.PerimeterSlabMinAreaM2
                || floor.get_BoundingBox(null) is not BoundingBoxXYZ box
                || box.Max.Z > cutZ)
            {
                continue;
            }

            IReadOnlyList<(XYZ Start, XYZ End)>? outer = SlabEdgeGaps.LargestLoop(HostObjectUtils.GetTopFaces(floor)
                .Select(reference => floor.GetGeometryObjectFromReference(reference))
                .OfType<PlanarFace>()
                .SelectMany(static face => face.GetEdgesAsCurveLoops())
                .Select(loop => (IReadOnlyList<(XYZ Start, XYZ End)>)[.. loop
                    .SelectMany(static curve => CurveHelper.TessellateSegments(curve, minSegmentLength: 0))
                    .Select(segment => (new XYZ(segment.Start.X, segment.Start.Y, cutZ), new XYZ(segment.End.X, segment.End.Y, cutZ)))]));
            if (outer is not null)
            {
                slabs.Add(new Slab(ElementIdHelper.GetRaw(floor.Id), outer));
            }
        }

        return slabs;
    }
}

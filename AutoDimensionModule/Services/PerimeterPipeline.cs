using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Perimeter: внешний seam Build (Finder → Contour → Offset). floodGrid не наружу.
internal static class PerimeterPipeline
{
    public static IReadOnlyList<PerimeterContour.ContourLine> Build(
        View view,
        IList<Element> collected,
        PlanHostSnapshot hosts)
    {
        (IReadOnlyList<ElementId> elementIds,
            var rawWallSegments,
            var columnAxisSegments,
            GridFloodFill? floodGrid) = PerimeterElementFinder.FindPerimeterElements(collected, hosts.CutElevation);

        if (elementIds.Count == 0)
        {
            return [];
        }

        PerimeterContour.BuildResult result = PerimeterContour.Build(
            rawWallSegments,
            columnAxisSegments,
            view,
            hosts);
        return PerimeterContourOffset.Apply(result.ContourLines, floodGrid).Lines;
    }
}

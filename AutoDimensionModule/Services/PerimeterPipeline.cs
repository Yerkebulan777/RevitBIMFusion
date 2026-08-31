using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Perimeter: внешний seam Build (Finder → Contour → Offset). floodGrid не наружу.
internal static class PerimeterPipeline
{
    public static IReadOnlyList<ContourLine> Build(View view, IList<Element> collected, PlanHostSnapshot hosts)
    {
        (IReadOnlyList<ElementId> elementIds,
            IReadOnlyList<WallContourSourceSegment>? rawWallSegments,
            IReadOnlyList<WallContourSourceSegment>? columnAxisSegments,
            GridFloodFill? floodGrid) = PerimeterElementFinder.FindPerimeterElements(collected, hosts.CutElevation);

        if (elementIds.Count == 0)
        {
            return [];
        }

        return PerimeterContourOffset.Apply(
            PerimeterContour.Build(rawWallSegments, columnAxisSegments, view, hosts),
            floodGrid);
    }
}

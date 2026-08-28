using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

internal sealed class DimensionCreator(
    View view,
    DimensionTextLayoutSession layout,
    ILogger? logger)
{
    public Dimension? Place(Line line, IReadOnlyList<long> ids, DimensionType type, DimensionTextLayoutContext context)
    {
        Dimension? dimension = PlanLineDimensioner.TryCreate(view, line, ids, type, logger);
        if (dimension is null)
        {
            return null;
        }

        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        if (!DimensionTextPositions.TryReadLayoutSegments(dimension, layoutSegments, handles))
        {
            return dimension;
        }

        layout.Place(dimension, context, layoutSegments, handles);
        return dimension;
    }
}

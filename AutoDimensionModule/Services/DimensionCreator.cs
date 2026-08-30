using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

// Revit-adapter размещения одной цепочки: TryCreate → сегменты текста → Session.Place.
internal static class DimensionCreator
{
    internal static void Place(
        View view,
        DimensionTextLayoutSession layout,
        ILogger? logger,
        Line line,
        IReadOnlyList<long> ids,
        DimensionType type,
        DimensionTextLayoutContext context)
    {
        Dimension? dimension = PlanLineDimensioner.TryCreate(view, line, ids, type, logger);
        if (dimension is null)
        {
            return;
        }

        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        if (!DimensionTextPositions.TryReadLayoutSegments(dimension, layoutSegments, handles))
        {
            return;
        }

        layout.Place(dimension, context, layoutSegments, handles);
    }
}

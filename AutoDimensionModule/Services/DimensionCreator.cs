using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

internal sealed class DimensionCreator(View view, DimensionTextLayoutSession layout, ILogger? logger)
{
    public Dimension? Place(Line line, IReadOnlyList<long> ids, DimensionType type, DimensionTextLayoutContext context)
    {
        Dimension? dimension = PlanLineDimensioner.TryCreate(view, line, ids, type, logger);
        if (dimension is not null)
        {
            layout.Place(dimension, context);
        }

        return dimension;
    }
}

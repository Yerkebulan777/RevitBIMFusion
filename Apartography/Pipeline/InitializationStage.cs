
using Apartography.Services;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace Apartography.Pipeline;

public sealed class InitializationStage : IAnalysisStage
{
    public AnalysisContext Execute(AnalysisContext context)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.Logger, nameof(context.Logger));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.Document, nameof(context.Document));

        context.Logger.LogDebug("Starting initialization stage");

        context.MappingManager = LoadMappings(context);
        context.Levels = LevelHelper.GetSortedLevels(context.Document);
        context.StairPoints = FindStairInstances(context.Document, context.Logger);

        context.Logger.LogDebug("Initialization complete: {StairCount} stairs, {LevelCount} levels", context.StairPoints.Count, context.Levels.Count);

        return context;
    }

    private RoomMappingManager LoadMappings(AnalysisContext context)
    {
        RoomMappingManager mappingManager = new(context.Logger);
        mappingManager.LoadMappingsFromXml();
        return mappingManager;
    }

    private List<XYZ> FindStairInstances(Document doc, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doc, nameof(doc));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        List<XYZ> points = [];

        try
        {
            IList<Element> stairs = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Stairs)
                .WhereElementIsNotElementType()
                .ToElements();

            foreach (Element stair in stairs)
            {
                BoundingBoxXYZ? bbox = stair.get_BoundingBox(null);

                if (bbox != null)
                {
                    points.Add((bbox.Min + bbox.Max) / 2.0);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error finding stair instances");
        }

        return points;
    }



}

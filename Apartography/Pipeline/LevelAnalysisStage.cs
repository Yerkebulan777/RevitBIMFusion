
using Apartography.Analyzers;
using Apartography.Model;
using Apartography.Services;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;

namespace Apartography.Pipeline;

public sealed class LevelAnalysisStage : IAnalysisStage
{
    public AnalysisContext Execute(AnalysisContext context)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.Document, nameof(context.Document));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.Logger, nameof(context.Logger));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.MappingManager, nameof(context.MappingManager));

        context.Logger.LogDebug("Starting level analysis stage");

        foreach (Level level in context.Levels.Where(lvl => lvl.IsValidObject))
        {
            if (TryGetActivePhase(level, context.Logger, out Phase? activePhase))
            {
                context.Logger.LogInformation("Analyzing level: {LevelName}", level.Name);

                List<RoomGroup> levelGroups = AnalyzeSingleLevel(context, level, activePhase!);
                context.AllGroups.AddRange(levelGroups);
            }
        }

        context.Logger.LogDebug("Level analysis complete: {GroupCount} groups found", context.AllGroups.Count);

        return context;
    }

    private List<RoomGroup> AnalyzeSingleLevel(AnalysisContext context, Level level, Phase activePhase)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(level, nameof(level));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(activePhase, nameof(activePhase));

        List<Room> rooms = GetRoomsOnLevel(level, context.Logger);

        if (rooms.Count == 0)
        {
            return [];
        }

        List<DoorInfo> doors = ExtractDoors(context.Document, level, activePhase, context.Logger);
        Dictionary<ElementId, RoomInfo> graph = BuildGraph(rooms, doors, context.MappingManager!);
        List<RoomGroup> groups = DetectAndClassifyGroups(graph, context);
        AssignNumbers(groups, doors, graph, context);

        context.Logger.LogDebug("{LevelName}: {RoomCount} rooms, {GroupCount} groups", level.Name, rooms.Count, groups.Count);

        return groups;
    }

    private List<Room> GetRoomsOnLevel(Level level, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(level, nameof(level));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        try
        {
            ElementLevelFilter levelFilter = new(level.Id);
            List<Room> roomsOnLevel = [.. new FilteredElementCollector(level.Document)
                .WherePasses(new RoomFilter())
                .WherePasses(levelFilter)
                .OfType<Room>()];

            return roomsOnLevel;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error getting rooms on level {LevelName}: {Error}",
                level.Name, ex.Message);
            throw;
        }
    }

    private List<DoorInfo> ExtractDoors(Document doc, Level level, Phase activePhase, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doc, nameof(doc));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(level, nameof(level));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(activePhase, nameof(activePhase));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        DoorAnalyzer doorAnalyzer = new(logger);
        return doorAnalyzer.ExtractDoors(doc, level, activePhase);
    }

    private Dictionary<ElementId, RoomInfo> BuildGraph(List<Room> rooms, List<DoorInfo> doors, RoomMappingManager mappingManager)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(rooms, nameof(rooms));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doors, nameof(doors));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(mappingManager, nameof(mappingManager));

        return RoomGraphBuilder.BuildGraph(rooms, doors, mappingManager);
    }

    private List<RoomGroup> DetectAndClassifyGroups(Dictionary<ElementId, RoomInfo> graph, AnalysisContext context)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(graph, nameof(graph));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));

        List<XYZ> liftPoints = FindRoomsByName(graph.Values, RoomNames.Lift);
        List<XYZ> tambourPoints = FindRoomsByName(graph.Values, RoomNames.Tambour);
        XYZ planCenter = CalculatePlanCenter(graph.Values);
        (double planWidth, double planHeight) = CalculatePlanDimensions(graph.Values);

        GraphContext graphContext = new()
        {
            Graph = graph,
            LiftPoints = liftPoints,
            StairPoints = context.StairPoints,
            TambourPoints = tambourPoints,
            PlanCenter = planCenter,
            PlanHeight = planHeight,
            PlanWidth = planWidth
        };

        List<RoomInfo> corridors = DetectCorridors(graphContext, context.Logger);
        List<RoomGroup> groups = GroupRooms(graph, corridors);
        ClassifyGroups(groups);

        return groups;
    }

    private List<RoomInfo> DetectCorridors(GraphContext graphContext, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(graphContext, nameof(graphContext));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        CorridorWeightCalculator.GraphContext legacyContext = new()
        {
            Graph = graphContext.Graph,
            LiftPoints = graphContext.LiftPoints,
            StairPoints = graphContext.StairPoints,
            TambourPoints = graphContext.TambourPoints,
            PlanCenter = graphContext.PlanCenter,
            PlanHeight = graphContext.PlanHeight,
            PlanWidth = graphContext.PlanWidth
        };

        CorridorDetector corridorDetector = new(logger);
        return corridorDetector.DetectCorridors(legacyContext);
    }

    private List<RoomGroup> GroupRooms(Dictionary<ElementId, RoomInfo> graph, List<RoomInfo> corridors)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(graph, nameof(graph));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(corridors, nameof(corridors));

        return RoomGroupingService.GroupRooms(graph, corridors);
    }

    private void ClassifyGroups(List<RoomGroup> groups)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(groups, nameof(groups));
        GroupClassifier.ClassifyGroups(groups);
    }

    private void AssignNumbers(List<RoomGroup> groups, List<DoorInfo> doors, Dictionary<ElementId, RoomInfo> graph, AnalysisContext context)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doors, nameof(doors));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(graph, nameof(graph));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(groups, nameof(groups));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));

        List<RoomInfo> corridors = graph.Values
            .Where(r => r.IsCorridorCandidate)
            .ToList();

        XYZ entrancePoint = FindEntrancePoint(doors, context.Logger);
        XYZ stairPoint = FindStairPoint(corridors, context.StairPoints, context.Logger);

        NumberingService.AssignNumbers(groups, entrancePoint, stairPoint);
    }

    private XYZ FindEntrancePoint(List<DoorInfo> doors, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doors, nameof(doors));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        try
        {
            DoorInfo? entranceDoor = doors
                .Where(d => d.IsExterior)
                .OrderByDescending(d => d.Width)
                .FirstOrDefault();

            return entranceDoor?.Door?.Location is LocationPoint loc ? loc.Point : XYZ.Zero;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error finding entrance point");
            return XYZ.Zero;
        }
    }

    private XYZ FindStairPoint(List<RoomInfo> corridors, List<XYZ> stairInstances, ILogger logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(corridors, nameof(corridors));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(stairInstances, nameof(stairInstances));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

        try
        {
            RoomInfo? stairCorridor = corridors.FirstOrDefault(c =>
                c.Room?.Name?.ToLower().Contains(RoomNames.LiftCorridor) == true ||
                c.Room?.Name?.ToLower().Contains(RoomNames.Stairway) == true);

            return stairCorridor?.Room?.Location is LocationPoint loc
                ? loc.Point
                : stairInstances.Count > 0
                ? stairInstances[0]
                : corridors.FirstOrDefault()?.Room?.Location is LocationPoint defaultLoc
                ? defaultLoc.Point
                : XYZ.Zero;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error finding stair point");
            return XYZ.Zero;
        }
    }

    private List<XYZ> FindRoomsByName(IEnumerable<RoomInfo> rooms, string keyword)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(rooms, nameof(rooms));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(keyword, nameof(keyword));

        List<XYZ> points = [];

        foreach (RoomInfo room in rooms)
        {
            if (room.Room?.Name?.ToLower().Contains(keyword) == true)
            {
                if (room.Room.Location is LocationPoint loc)
                {
                    points.Add(loc.Point);
                }
            }
        }

        return points;
    }

    private XYZ CalculatePlanCenter(IEnumerable<RoomInfo> rooms)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(rooms, nameof(rooms));

        double sumX = 0;
        double sumY = 0;
        double sumZ = 0;
        int count = 0;

        foreach (RoomInfo room in rooms)
        {
            if (room.Room.Location is LocationPoint loc)
            {
                sumX += loc.Point.X;
                sumY += loc.Point.Y;
                sumZ += loc.Point.Z;
                count++;
            }
        }

        return count == 0 ? XYZ.Zero : new XYZ(sumX / count, sumY / count, sumZ / count);
    }

    private (double width, double height) CalculatePlanDimensions(IEnumerable<RoomInfo> rooms)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(rooms, nameof(rooms));

        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;

        bool hasData = false;

        foreach (RoomInfo room in rooms)
        {
            BoundingBoxXYZ? bbox = room.Room.get_BoundingBox(null);
            if (bbox != null)
            {
                minX = Math.Min(minX, bbox.Min.X);
                maxX = Math.Max(maxX, bbox.Max.X);
                minY = Math.Min(minY, bbox.Min.Y);
                maxY = Math.Max(maxY, bbox.Max.Y);
                hasData = true;
            }
        }

        if (!hasData)
        {
            return (0, 0);
        }

        const double feetToMeters = 0.3048;
        double width = (maxX - minX) * feetToMeters;
        double height = (maxY - minY) * feetToMeters;

        return (width, height);
    }

    private bool TryGetActivePhase(Level level, ILogger logger, out Phase? activePhase)
    {
        activePhase = null;
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(level, nameof(level));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));
        Document doc = level.Document;

        try
        {
            ViewPlan? planView = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewPlan))
                .Cast<ViewPlan>()
                .FirstOrDefault(v => v.GenLevel?.Id == level.Id);

            if (planView == null)
            {
                return false;
            }

            Parameter? phaseParam = planView.get_Parameter(BuiltInParameter.VIEW_PHASE);

            if (phaseParam == null || !phaseParam.HasValue)
            {
                return false;
            }

            Element? phaseElement = doc.GetElement(phaseParam.AsElementId());

            if (phaseElement is Phase phase)
            {
                activePhase = phase;
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error determining phase for level {LevelName}", level.Name);
            return false;
        }
    }
}

using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public sealed class RoomAnalyzer(ILogger logger)
    {
        private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));


        public List<RoomInfo> Analyze(Document doc)
        {
            var dependencies = InitializeDependencies(doc);
            List<RoomGroup> allGroups = AnalyzeLevels(doc, dependencies);
            List<RoomInfo> result = ProcessAndLogResults(allGroups);

            return result;
        }

        private AnalysisDependencies InitializeDependencies(Document doc)
        {
            RoomMappingManager mappingManager = new(_logger);
            mappingManager.LoadMappingsFromXml();

            List<XYZ> stairPoints = FindStairInstances(doc);
            List<Level> levels = CollectorHelper.GetSortedLevels(doc);

            return new AnalysisDependencies
            {
                MappingManager = mappingManager,
                StairPoints = stairPoints,
                Levels = levels
            };
        }

        private List<RoomGroup> AnalyzeLevels(Document doc, AnalysisDependencies dependencies)
        {
            List<RoomGroup> allGroups = [];

            foreach (Level level in dependencies.Levels.Where(lvl => lvl.IsValidObject))
            {
                if (TryGetActivePhase(level, out Phase activePhase))
                {
                    _logger?.LogInformation("Анализ уровня: {LevelName}", level.Name);

                    List<RoomGroup> levelGroups = AnalyzeLevel(doc, level, activePhase, dependencies);
                    allGroups.AddRange(levelGroups);
                }
            }

            return allGroups;
        }

        private List<RoomGroup> AnalyzeLevel(Document doc, Level level, Phase activePhase, AnalysisDependencies dependencies)
        {
            List<Room> roomsOnLevel = GetRoomsOnLevel(level);

            if (roomsOnLevel.Count == 0)
            {
                return [];
            }

            DoorAnalyzer doorAnalyzer = new(_logger!);
            List<DoorInfo> doors = doorAnalyzer.ExtractDoors(doc, level, activePhase);

            Dictionary<ElementId, RoomInfo> graph = BuildRoomGraph(roomsOnLevel, doors, dependencies);

            List<RoomGroup> groups = DetectAndClassifyGroups(graph, dependencies);

            AssignGroupNumbers(groups, doors, graph, dependencies);

            _logger?.LogDebug("{LevelName}: {RoomCount} помещений, {GroupCount} групп", 
                level.Name, roomsOnLevel.Count, groups.Count);

            return groups;
        }

        private Dictionary<ElementId, RoomInfo> BuildRoomGraph(List<Room> roomsOnLevel, List<DoorInfo> doors, AnalysisDependencies dependencies)
        {
            return RoomGraphBuilder.BuildGraph(roomsOnLevel, doors, dependencies.MappingManager);
        }

        private List<RoomGroup> DetectAndClassifyGroups(Dictionary<ElementId, RoomInfo> graph, AnalysisDependencies dependencies)
        {
            List<XYZ> liftPoints = FindRoomsByName(graph.Values, "лифт");
            List<XYZ> tambourPoints = FindRoomsByName(graph.Values, "тамбур");
            XYZ planCenter = CalculatePlanCenter(graph.Values);
            (double planWidth, double planHeight) = CalculatePlanDimensions(graph.Values);

            CorridorWeightCalculator.GraphContext context = new()
            {
                Graph = graph,
                LiftPoints = liftPoints,
                StairPoints = dependencies.StairPoints,
                TambourPoints = tambourPoints,
                PlanCenter = planCenter,
                PlanHeight = planHeight,
                PlanWidth = planWidth,
            };

            CorridorDetector corridorDetector = new(_logger!);
            List<RoomInfo> corridors = corridorDetector.DetectCorridors(context);

            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);
            GroupClassifier.ClassifyGroups(groups);

            return groups;
        }

        private void AssignGroupNumbers(
            List<RoomGroup> groups, 
            List<DoorInfo> doors, 
            Dictionary<ElementId, RoomInfo> graph,
            AnalysisDependencies dependencies)
        {
            // Находим коридоры для определения точки лестницы
            List<RoomInfo> corridors = graph.Values
                .Where(r => r.IsCorridorCandidate)
                .ToList();

            XYZ entrancePoint = FindEntrancePoint(doors);
            XYZ stairPoint = FindStairPoint(corridors, dependencies.StairPoints);

            NumberingService.AssignNumbers(groups, entrancePoint, stairPoint);
        }

        private List<RoomInfo> ProcessAndLogResults(List<RoomGroup> allGroups)
        {
            List<RoomInfo> result = ProcessGroups(allGroups);
            int apartmentCount = result.Select(r => r.ApartmentNumber).Distinct().Count();
            
            _logger?.LogInformation("Завершено: {ApartmentCount} кв., {RoomCount} помещений", 
                apartmentCount, result.Count);

            return result;
        }

        private sealed class AnalysisDependencies
        {
            public required RoomMappingManager MappingManager { get; init; }
            public required List<XYZ> StairPoints { get; init; }
            public required List<Level> Levels { get; init; }
        }


        private bool TryGetActivePhase(Level level, out Phase activePhase)
        {
            activePhase = null!;
            Document doc = level.Document;
            try
            {
                // Попытка найти план этажа для данного уровня
                ViewPlan planView = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => v.GenLevel?.Id == level.Id);

                if (planView != null)
                {
                    Parameter phaseParam = planView.get_Parameter(BuiltInParameter.VIEW_PHASE);

                    if (phaseParam != null && phaseParam.HasValue)
                    {
                        Element phaseElement = doc.GetElement(phaseParam.AsElementId());

                        if (phaseElement is Phase phase)
                        {
                            activePhase = phase;
                            return true;
                        }
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при определении фазы для уровня {LevelName}", level.Name);
                return false;
            }
        }

        private List<Room> GetRoomsOnLevel(Level level)
        {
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
                _logger?.LogError(ex, "Помещения {LevelName}: {Error}", level.Name, ex.Message);
                throw;
            }
        }

        private List<RoomInfo> ProcessGroups(List<RoomGroup> groups)
        {
            List<RoomInfo> allRoomInfos = [];

            foreach (RoomGroup group in groups.Where(grp => grp.Type == RoomCategoryType.Residential))
            {
                foreach (RoomInfo roomInfo in group.Rooms)
                {
                    roomInfo.ApartmentNumber = group.ApartmentNumber;
                    allRoomInfos.Add(roomInfo);
                }
            }

            return allRoomInfos;
        }

        private XYZ FindEntrancePoint(List<DoorInfo> doors)
        {
            try
            {
                DoorInfo? entranceDoor = doors.Where(d => d.IsExterior).OrderByDescending(d => d.Width).FirstOrDefault();

                return entranceDoor?.Door?.Location is LocationPoint loc ? loc.Point : XYZ.Zero;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Точка входа: {Error}", ex.Message);
                return XYZ.Zero;
            }
        }

        private XYZ FindStairPoint(List<RoomInfo> corridors, List<XYZ> stairInstances)
        {
            try
            {
                // 1. Ищем в коридорах (ЛК)
                RoomInfo? stairCorridor = corridors.FirstOrDefault(c =>
                    c.Room?.Name?.ToLower().Contains("лк") == true ||
                    c.Room?.Name?.ToLower().Contains("лестн") == true);

                if (stairCorridor?.Room?.Location is LocationPoint loc)
                {
                    return loc.Point;
                }

                // 2. Если не нашли, берем ближайшую лестницу-инстанс
                if (stairInstances.Count > 0)
                {
                    // Берем первую попавшуюся или можно искать ближайшую к центру (но центра тут нет)
                    return stairInstances[0];
                }

                // 3. Дефолт
                return corridors.FirstOrDefault()?.Room?.Location is LocationPoint defaultLoc
                    ? defaultLoc.Point
                    : XYZ.Zero;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Точка лестницы: {Error}", ex.Message);
                return XYZ.Zero;
            }
        }

        // --- Новые вспомогательные методы ---

        private List<XYZ> FindStairInstances(Document doc)
        {
            List<XYZ> points = [];
            try
            {
                // Ищем все экземпляры категории "Лестницы" (Stairs)
                IList<Element> stairs = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_Stairs)
                    .WhereElementIsNotElementType()
                    .ToElements();

                foreach (Element? stair in stairs)
                {
                    // Получаем BoundingBox для определения центра
                    BoundingBoxXYZ bbox = stair.get_BoundingBox(null);
                    if (bbox != null)
                    {
                        points.Add((bbox.Min + bbox.Max) / 2.0);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Ошибка поиска лестниц: {Error}", ex.Message);
            }
            return points;
        }

        private List<XYZ> FindRoomsByName(IEnumerable<RoomInfo> rooms, string keyword)
        {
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
            double sumX = 0, sumY = 0, sumZ = 0;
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
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            bool hasData = false;

            foreach (RoomInfo room in rooms)
            {
                BoundingBoxXYZ bbox = room.Room.get_BoundingBox(null);
                if (bbox != null)
                {
                    if (bbox.Min.X < minX)
                    {
                        minX = bbox.Min.X;
                    }

                    if (bbox.Max.X > maxX)
                    {
                        maxX = bbox.Max.X;
                    }

                    if (bbox.Min.Y < minY)
                    {
                        minY = bbox.Min.Y;
                    }

                    if (bbox.Max.Y > maxY)
                    {
                        maxY = bbox.Max.Y;
                    }

                    hasData = true;
                }
            }

            if (!hasData)
            {
                return (0, 0);
            }

            // Размеры в футах -> метры
            double width = (maxX - minX) * 0.3048;
            double height = (maxY - minY) * 0.3048;

            return (width, height);
        }
    }
}

using ApartmentCalculator.Model;
using ApartmentCalculator.Interfaces;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Logger;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public sealed class BuildingAnalyzer : IBuildingAnalyzer
    {
        private const int ElevationOffsetMm = -1000;
        private readonly IModuleLogger? _logger;

        public BuildingAnalyzer(IModuleLogger? logger = null)
        {
            _logger = logger ?? LoggerFactory.CreateLogger<BuildingAnalyzer>();
        }

        public List<RoomInfo> Analyze(Document doc)
        {
            try
            {
                _logger?.Information("Начало анализа здания: {DocTitle}", doc.Title);
                
                if (doc == null)
                    throw new ArgumentNullException(nameof(doc));
                if (!doc.IsModifiable)
                    throw new InvalidOperationException("Документ должен быть доступен для редактирования");

                List<RoomGroup> allGroups = [];

                Phase activePhase = GetActivePhase(doc);
                _logger?.Information("Получена активная фаза: {PhaseName}", activePhase.Name);

                RoomMappingManager.LoadMappingsFromXml();
                _logger?.Information("Маппинги помещений загружены");

                foreach (Level level in CollectorHelper.GetSortedLevels(doc))
                {
                    try
                    {
                        double elevation = UnitManager.FootToMm(level.ProjectElevation);
                        _logger?.Debug("Обработка уровня: {LevelName}, высота: {Elevation}мм", level.Name, elevation);

                        if (elevation > ElevationOffsetMm)
                        {
                            List<Room> roomsOnLevel = GetRoomsOnLevel(level);
                            _logger?.Debug("Найдено {RoomCount} помещений на уровне {LevelName}", roomsOnLevel.Count, level.Name);

                            List<DoorInfo> doors = DoorAnalyzer.ExtractDoors(doc, level, activePhase);
                            _logger?.Debug("Найдено {DoorCount} дверей на уровне {LevelName}", doors.Count, level.Name);

                            Dictionary<ElementId, RoomInfo> graph = RoomGraphBuilder.BuildGraph(roomsOnLevel, doors);
                            _logger?.Debug("Построен граф с {NodeCount} узлами", graph.Count);

                            List<RoomInfo> corridors = CorridorDetector.DetectCorridors(graph, doors);
                            _logger?.Debug("Обнаружено {CorridorCount} коридоров", corridors.Count);

                            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);
                            _logger?.Debug("Создано {GroupCount} групп помещений", groups.Count);

                            GroupClassifier.ClassifyGroups(groups);

                            XYZ entrancePoint = FindEntrancePoint(doors);
                            XYZ stairPoint = FindStairPoint(corridors);

                            ApartmentNumberingService.AssignNumbers(groups, entrancePoint, stairPoint);

                            allGroups.AddRange(groups);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Error("Ошибка при обработке уровня {LevelName}: {Error}", level.Name, ex.Message);
                        // Продолжаем обработку других уровней
                    }
                }

                var result = ProcessGroups(allGroups);
                _logger?.Information("Анализ здания завершён. Найдено {ApartmentCount} квартир с {RoomCount} помещениями",
                    result.Select(r => r.ApartmentNumber).Distinct().Count(), result.Count);
                
                return result;
            }
            catch (Exception ex)
            {
                _logger?.Fatal(ex, "Критическая ошибка при анализе здания {DocTitle}", doc?.Title ?? "Unknown");
                throw new InvalidOperationException("Анализ здания завершился неудачно", ex);
            }
        }


        private Phase GetActivePhase(Document doc)
        {
            try
            {
                View activeView = doc.ActiveView;
                
                if (activeView == null)
                    throw new InvalidOperationException("Активное представление не найдено");

                Parameter phaseParameter = activeView.get_Parameter(BuiltInParameter.VIEW_PHASE);

                if (phaseParameter != null)
                {
                    ElementId phaseId = phaseParameter.AsElementId();

                    if (phaseId != null && phaseId != ElementId.InvalidElementId)
                    {
                        Element phase = doc.GetElement(phaseId);

                        if (phase is Phase result)
                        {
                            return result;
                        }
                    }
                }

                throw new Exception("Активная фаза не может быть определена из активного представления.");
            }
            catch (Exception ex)
            {
                _logger?.Error("Ошибка при получении активной фазы: {Error}", ex.Message);
                throw;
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
                _logger?.Error("Ошибка при получении помещений на уровне {LevelName}: {Error}", level.Name, ex.Message);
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
                DoorInfo entranceDoor = doors.Where(d => d.IsExterior).OrderByDescending(d => d.Width).FirstOrDefault();

                return entranceDoor?.Door?.Location is LocationPoint loc ? loc.Point : XYZ.Zero;
            }
            catch (Exception ex)
            {
                _logger?.Warning("Не удалось найти точку входа: {Error}", ex.Message);
                return XYZ.Zero;
            }
        }

        private XYZ FindStairPoint(List<RoomInfo> corridors)
        {
            try
            {
                RoomInfo stairCorridor = corridors.FirstOrDefault(c =>
                    c.Room?.Name?.ToLower().Contains("лк") == true ||
                    c.Room?.Name?.ToLower().Contains("лестн") == true);

                return stairCorridor?.Room?.Location is LocationPoint loc
                    ? loc.Point
                    : corridors.FirstOrDefault()?.Room?.Location is LocationPoint defaultLoc
                    ? defaultLoc.Point
                    : XYZ.Zero;
            }
            catch (Exception ex)
            {
                _logger?.Warning("Не удалось найти точку лестницы: {Error}", ex.Message);
                return XYZ.Zero;
            }
        }



    }
}

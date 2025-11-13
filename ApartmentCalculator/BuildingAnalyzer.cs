using ApartmentCalculator.Interfaces;
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Logger;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public sealed class BuildingAnalyzer(IModuleLogger? logger = null) : IBuildingAnalyzer
    {
        private readonly IModuleLogger? _logger = logger ?? LoggerFactory.CreateLogger<BuildingAnalyzer>();
        private const int ElevationOffsetMm = -1000;


        public List<RoomInfo> Analyze(Document doc)
        {
            try
            {
                if (doc == null)
                {
                    throw new ArgumentNullException(nameof(doc));
                }

                if (!doc.IsModifiable)
                {
                    throw new InvalidOperationException("Документ должен быть доступен для редактирования");
                }

                List<RoomGroup> allGroups = [];

                Phase activePhase = GetActivePhase(doc);
                _logger?.Information("Активная фаза: {PhaseName}", activePhase.Name);

                RoomMappingManager.LoadMappingsFromXml();

                foreach (Level level in CollectorHelper.GetSortedLevels(doc))
                {
                    try
                    {
                        double elevation = UnitManager.FootToMm(level.ProjectElevation);

                        if (elevation > ElevationOffsetMm)
                        {
                            List<Room> roomsOnLevel = GetRoomsOnLevel(level);
                            List<DoorInfo> doors = DoorAnalyzer.ExtractDoors(doc, level, activePhase);
                            Dictionary<ElementId, RoomInfo> graph = RoomGraphBuilder.BuildGraph(roomsOnLevel, doors);
                            List<RoomInfo> corridors = CorridorDetector.DetectCorridors(graph, doors);
                            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);

                            GroupClassifier.ClassifyGroups(groups);

                            XYZ entrancePoint = FindEntrancePoint(doors);
                            XYZ stairPoint = FindStairPoint(corridors);

                            ApartmentNumberingService.AssignNumbers(groups, entrancePoint, stairPoint);

                            allGroups.AddRange(groups);
                            
                            _logger?.Debug("{LevelName}: {RoomCount} помещений, {GroupCount} групп", level.Name, roomsOnLevel.Count, groups.Count);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Error("Уровень {LevelName}: {Error}", level.Name, ex.Message);
                    }
                }

                List<RoomInfo> result = ProcessGroups(allGroups);
                int apartmentCount = result.Select(r => r.ApartmentNumber).Distinct().Count();
                _logger?.Information("Завершено: {ApartmentCount} кв., {RoomCount} помещений", apartmentCount, result.Count);

                return result;
            }
            catch (Exception ex)
            {
                _logger?.Fatal(ex, "Ошибка анализа: {DocTitle}", doc?.Title ?? "Unknown");
                throw new InvalidOperationException("Анализ здания завершился неудачно", ex);
            }
        }


        private Phase GetActivePhase(Document doc)
        {
            try
            {
                View activeView = doc.ActiveView;

                if (activeView == null)
                {
                    throw new InvalidOperationException("Активное представление не найдено");
                }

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
                _logger?.Error("Ошибка фазы: {Error}", ex.Message);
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
                _logger?.Error("Помещения {LevelName}: {Error}", level.Name, ex.Message);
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
                _logger?.Warning("Точка входа: {Error}", ex.Message);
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
                _logger?.Warning("Точка лестницы: {Error}", ex.Message);
                return XYZ.Zero;
            }
        }



    }
}

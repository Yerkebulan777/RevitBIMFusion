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

        private const int ElevationOffsetMm = -3000;

        public List<RoomInfo> Analyze(Document doc)
        {
            List<RoomGroup> allGroups = [];

            Phase activePhase = GetActivePhase(doc);

            RoomMappingManager mappingManager = new(_logger);
            mappingManager.LoadMappingsFromXml();

            List<XYZ> stairPoints = FindStairInstances(doc);

            List<Level> levels = CollectorHelper.GetSortedLevels(doc);

            _logger?.LogDebug("Найдено лестниц (семейства): {HasItems}", stairPoints.Count);

            foreach (Level level in levels.Where(lvl => lvl.IsValidObject))
            {
                try
                {
                    double elevation = UnitManager.FootToMm(level.ProjectElevation);

                    if (elevation > ElevationOffsetMm)
                    {
                        _logger?.LogInformation("Анализ уровня: {LevelName}", level.Name);

                        List<Room> roomsOnLevel = GetRoomsOnLevel(level);

                        if (roomsOnLevel.Count > 0)
                        {
                            // Извлечь двери
                            DoorAnalyzer doorAnalyzer = new(_logger!);
                            List<DoorInfo> doors = doorAnalyzer.ExtractDoors(doc, level, activePhase);

                            // Построение графа
                            Dictionary<ElementId, RoomInfo> graph = RoomGraphBuilder.BuildGraph(roomsOnLevel, doors, mappingManager);

                            // Дополнительные инфраструктурные объекты на этаже (Лифты, Тамбуры по имени)
                            List<XYZ> liftPoints = FindRoomsByName(graph.Values, "лифт");
                            List<XYZ> tambourPoints = FindRoomsByName(graph.Values, "тамбур");

                            // Вычислить геометрический центр плана
                            XYZ planCenter = CalculatePlanCenter(graph.Values);

                            (double planWidth, double planHeight) = CalculatePlanDimensions(graph.Values);

                            // Создаем контекст графа для калькулятора весов
                            CorridorWeightCalculator.GraphContext context = new()
                            {
                                Graph = graph,
                                StairPoints = stairPoints,
                                LiftPoints = liftPoints,
                                TambourPoints = tambourPoints,
                                PlanCenter = planCenter,
                                PlanWidth = planWidth,
                                PlanHeight = planHeight
                            };

                            // Детекция коридоров (через веса)
                            CorridorDetector corridorDetector = new(_logger!);
                            List<RoomInfo> corridors = corridorDetector.DetectCorridors(context);

                            // Группировка
                            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);

                            // Классификация
                            GroupClassifier.ClassifyGroups(groups);

                            // Нумерация
                            XYZ entrancePoint = FindEntrancePoint(doors);
                            XYZ stairPoint = FindStairPoint(corridors, stairPoints);

                            NumberingService.AssignNumbers(groups, entrancePoint, stairPoint);

                            allGroups.AddRange(groups);

                            _logger?.LogDebug("{LevelName}: {RoomCount} помещений, {GroupCount} групп", level.Name, roomsOnLevel.Count, groups.Count);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Уровень {LevelName}: {Error}", level.Name, ex.Message);
                }
            }

            List<RoomInfo> result = ProcessGroups(allGroups);
            int apartmentCount = result.Select(r => r.ApartmentNumber).Distinct().Count();
            _logger?.LogInformation("Завершено: {ApartmentCount} кв., {RoomCount} помещений", apartmentCount, result.Count);

            return result;
        }


        private Phase GetActivePhase(Document doc)
        {
            try
            {
                View activeView = doc.ActiveView;
                
                // Попытка получить фазу из активного вида
                if (activeView != null && !activeView.IsTemplate)
                {
                    Parameter phaseParameter = activeView.get_Parameter(BuiltInParameter.VIEW_PHASE);

                    if (phaseParameter != null && phaseParameter.HasValue)
                    {
                        ElementId phaseId = phaseParameter.AsElementId();

                        if (phaseId != null && phaseId != ElementId.InvalidElementId)
                        {
                            Element phaseElement = doc.GetElement(phaseId);

                            if (phaseElement is Phase phase)
                            {
                                _logger?.LogDebug("Фаза получена из активного вида: {PhaseName}", phase.Name);
                                return phase;
                            }
                        }
                    }
                }

                // Fallback: получаем последнюю фазу из документа
                PhaseArray phases = doc.Phases;
                
                if (phases != null && phases.Size > 0)
                {
                    Phase lastPhase = phases.get_Item(phases.Size - 1);
                    _logger?.LogInformation("Фаза не найдена в активном виде. Используется последняя фаза проекта: {PhaseName}", lastPhase.Name);
                    return lastPhase;
                }

                throw new InvalidOperationException("В проекте не найдено ни одной фазы.");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при получении фазы проекта");
                throw new InvalidOperationException("Не удалось определить активную фазу проекта. Убедитесь, что в проекте существует хотя бы одна фаза.", ex);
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
                var stairs = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_Stairs)
                    .WhereElementIsNotElementType()
                    .ToElements();

                foreach (var stair in stairs)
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
            foreach (var room in rooms)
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

              foreach (var room in rooms)
              {
                  if (room.Room.Location is LocationPoint loc)
                  {
                      sumX += loc.Point.X;
                      sumY += loc.Point.Y;
                      sumZ += loc.Point.Z;
                      count++;
                  }
              }

              if (count == 0) return XYZ.Zero;
              return new XYZ(sumX / count, sumY / count, sumZ / count);
          }

          private (double width, double height) CalculatePlanDimensions(IEnumerable<RoomInfo> rooms)
          {
              double minX = double.MaxValue, maxX = double.MinValue;
              double minY = double.MaxValue, maxY = double.MinValue;
              bool hasData = false;

              foreach (var room in rooms)
              {
                  BoundingBoxXYZ bbox = room.Room.get_BoundingBox(null);
                  if (bbox != null)
                  {
                      if (bbox.Min.X < minX) minX = bbox.Min.X;
                      if (bbox.Max.X > maxX) maxX = bbox.Max.X;
                      if (bbox.Min.Y < minY) minY = bbox.Min.Y;
                      if (bbox.Max.Y > maxY) maxY = bbox.Max.Y;
                      hasData = true;
                  }
              }

              if (!hasData) return (0, 0);

              // Размеры в футах -> метры
              double width = (maxX - minX) * 0.3048;
              double height = (maxY - minY) * 0.3048;

              return (width, height);
          }
      }
    }

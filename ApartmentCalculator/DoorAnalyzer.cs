using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Logger;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public class DoorAnalyzer(IModuleLogger logger)
    {
        private readonly IModuleLogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        public List<DoorInfo> ExtractDoors(Document doc, Level level, Phase phase)
        {
            try
            {
                _logger?.Debug("Начинаем извлечение дверей для уровня {LevelName}", level.Name);
                
                List<DoorInfo> doors = [];
                const int MIN_DOOR_WIDTH_MM = 700;
                ElementLevelFilter levelFilter = new(level.Id);
                BuiltInCategory bic = BuiltInCategory.OST_Doors;
                Type familyInstanceType = typeof(FamilyInstance);

                IList<Element> doorInstances = CollectorHelper.GetElements(doc, bic, familyInstanceType, levelFilter);

                foreach (FamilyInstance door in doorInstances.Cast<FamilyInstance>())
                {
                    try
                    {
                        int width = GetDoorWidth(door);

                        if (width > MIN_DOOR_WIDTH_MM)
                        {
                            Room? toRoom = door.get_ToRoom(phase);
                            Room? fromRoom = door.get_FromRoom(phase);

                            // Если дверь не привязана к помещениям (нормально для наружных дверей)
                            if (toRoom is null && fromRoom is null)
                            {
                                _logger?.Warning("Дверь {DoorId} не привязана к помещениям - возможно это наружная дверь", door.Id);
                                continue; // Продолжаем обработку других дверей
                            }

                            DoorInfo doorInfo = new(door, width)
                            {
                                FromRoomId = fromRoom?.Id,
                                ToRoomId = toRoom?.Id,
                            };

                            doors.Add(doorInfo);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning("Ошибка при обработке двери {DoorId}: {Error}", door.Id, ex.Message);
                        // Продолжаем обработку других дверей
                    }
                }

                _logger?.Debug("Завершено извлечение дверей. Найдено {DoorCount} дверей", doors.Count);
                return doors;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Критическая ошибка при извлечении дверей с уровня {LevelName}", level.Name);
                throw new InvalidOperationException($"Не удалось извлечь двери с уровня {level.Name}", ex);
            }
        }

        private int GetDoorWidth(FamilyInstance door)
        {
            try
            {
                Parameter? widthParam = door.get_Parameter(BuiltInParameter.DOOR_WIDTH);
                
                if (widthParam == null)
                {
                    _logger?.Warning("Не удалось получить ширину двери {DoorId}", door.Id);
                    return 0;
                }

                return Convert.ToInt32(UnitManager.FootToMm(widthParam.AsDouble()));
            }
            catch (Exception ex)
            {
                _logger?.Warning("Ошибка при получении ширины двери {DoorId}: {Error}", door.Id, ex.Message);
                return 0;
            }
        }
    }
}

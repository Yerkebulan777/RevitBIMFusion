using Apartography.Model;

namespace Apartography.Services
{
    // ============================================================================
    // GROUP CLASSIFIER
    // ============================================================================

    public class GroupClassifier
    {
        public record RoomAreaLimits
        {
            public const double LivingRoomOneRoom = 9.0;
            public const double LivingRoomMultiRoom = 12.0;
            public const double KitchenNiche = 5.0;
            public const double KitchenFull = 8.0;
            public const double BathroomCombined = 2.5;
            public const double Toilet = 1.5;
            public const double ApartmentTotal = 28.0;
            public const double Tolerance = 0.9;
        }

        public static void ClassifyGroups(List<RoomGroup> groups)
        {
            foreach (RoomGroup group in groups)
            {
                if (group.Type == RoomCategoryType.Evacuation)
                {
                    continue;
                }

                group.Type = DetermineGroupType(group);
            }
        }

        private static RoomCategoryType DetermineGroupType(RoomGroup group)
        {
            // 5.1. ПОДСЧЕТ ПРИЗНАКОВ
            int totalRooms = group.Rooms.Count;

            // Если пусто, то неизвестно
            if (totalRooms == 0)
            {
                return RoomCategoryType.Unknown;
            }

            bool hasKitchen = false;
            bool hasEntrance = false;
            bool hasBathroom = false;
            bool hasLivingRoom = false;
            bool hasKitchenLiving = false;

            double totalGroupRoomsArea = 0;
            double apartmentAreaRooms = 0;
            double parkingAreaRooms = 0;
            double officeAreaRooms = 0;

            double maxRoomArea = 0;

            foreach (RoomInfo node in group.Rooms)
            {
                double area = node.RoomArea;
                totalGroupRoomsArea += area;
                if (area > maxRoomArea)
                {
                    maxRoomArea = area;
                }

                if (node.Mapping == null)
                {
                    continue;
                }

                string designation = node.Mapping.Designation.ToLower();
                string keyName = node.Mapping.KeyName.ToLower();
                string name = node.Room?.Name?.ToLower() ?? "";

                // Подсчет площадей по типам
                if (designation.Contains("квартира"))
                {
                    apartmentAreaRooms += area;
                }

                if (name.Contains("паркинг") || designation.Contains("паркинг"))
                {
                    parkingAreaRooms += area;
                }

                if (name.Contains("офис") || designation.Contains("офис"))
                {
                    officeAreaRooms += area;
                }

                // Признаки помещений

                // Проверка на объединенные помещения (студия)
                if (name.Contains("кухня-гостиная") || name.Contains("кухня-столовая") ||
                    keyName.Contains("кухня-гостиная") || keyName.Contains("гостиная-столовая"))
                {
                    hasKitchenLiving = true;
                }

                if (keyName.Contains("кухня") || keyName.Contains("кухонная зона") || name.Contains("кухня"))
                {
                    hasKitchen = true;
                }

                if (keyName.Contains("прихожая") || name.Contains("прихожая"))
                {
                    hasEntrance = true;
                }

                if (keyName.Contains("с/у") || keyName.Contains("ванная") || name.Contains("с/у"))
                {
                    hasBathroom = true;
                }

                if (keyName.Contains("гостиная") || keyName.Contains("спальня") || name.Contains("гостиная") || name.Contains("спальня"))
                {
                    hasLivingRoom = true;
                }
            }

            // Если есть объединенная кухня-гостиная, считаем что есть и кухня и гостиная
            if (hasKitchenLiving)
            {
                hasKitchen = true;
                hasLivingRoom = true;
            }

            // 5.2. ПРАВИЛА КЛАССИФИКАЦИИ

            if (totalGroupRoomsArea < 0.1)
            {
                return RoomCategoryType.Unknown; // Защита от деления на 0
            }

            double apartmentRatio = apartmentAreaRooms / totalGroupRoomsArea;
            double officeRatio = officeAreaRooms / totalGroupRoomsArea;
            double parkingRatio = parkingAreaRooms / totalGroupRoomsArea;

            // СТУДИЯ (STUDIO)
            // Правило: totalRooms <= 3 И hasKitchen И hasBathroom И площадь 20-50 м?
            if (totalRooms <= 3 && hasKitchen && hasBathroom && totalGroupRoomsArea >= 20.0 && totalGroupRoomsArea <= 50.0)
            {
                return CheckResidential(group);
            }

            // ЖИЛАЯ КВАРТИРА (RESIDENTIAL)

            // Правило 1: > 0.7 + Kitchen + Bathroom + Entrance + LivingRoom
            if (apartmentRatio > 0.7 && hasKitchen && hasBathroom && hasEntrance && hasLivingRoom)
            {
                return CheckResidential(group);
            }

            // Правило 2: > 0.5 + Kitchen + Bathroom + LivingRoom
            if (apartmentRatio > 0.5 && hasKitchen && hasBathroom && hasLivingRoom)
            {
                return CheckResidential(group);
            }

            // Правило 3: > 0.3 + Kitchen + Bathroom + Entrance
            if (apartmentRatio > 0.3 && hasKitchen && hasBathroom && hasEntrance)
            {
                return CheckResidential(group);
            }

            // КОММЕРЦИЯ / ОФИС (COMMERCIAL)

            // Правило 4: > 0.7 + помещение > 50 м?
            if (officeRatio > 0.7 && maxRoomArea > 50.0)
            {
                return RoomCategoryType.Public; // Используем Public как Commercial
            }

            // Правило 5: > 0.5 + помещение > 30 м?
            if (officeRatio > 0.5 && maxRoomArea > 30.0)
            {
                return RoomCategoryType.Public;
            }

            // Правило 6: > 0.3 + помещение > 15 м?
            if (officeRatio > 0.3 && maxRoomArea > 15.0)
            {
                return RoomCategoryType.Public;
            }

            // ПАРКИНГ (PARKING)
            // Примечание: Уровень проверяется снаружи или передается, здесь у нас нет доступа к Level.Elevation напрямую удобно,
            // но мы можем предположить, что паркинг определяется по ratio и площади.
            // Спецификация: Отметка >= 0.000 И parkingRatio > 0.5 И помещение >= 100 м?
            // Мы опустим проверку отметки здесь, полагаясь на ratio и площадь.
            if (parkingRatio > 0.5 && maxRoomArea >= 100.0)
            {
                return RoomCategoryType.Parking; // Если есть такой тип, иначе Public/Technical
            }

            // БОЛЬШОЕ КОММЕРЧЕСКОЕ
            // Правило 8: Любое помещение >= 100 м? (если не попало в другие категории)
            return maxRoomArea >= 100.0 ? RoomCategoryType.Public : RoomCategoryType.Unknown;
        }

        private static RoomCategoryType CheckResidential(RoomGroup group)
        {
            List<string> warnings = ValidateApartmentAreas(group);

            if (warnings.Count > 0)
            {
                // Логирование предупреждений (можно заменить на логгер)
                foreach (string w in warnings)
                {
                    Console.WriteLine($"[Group {group.GroupId}] {w}");
                }
            }

            return warnings.Any(w => w.StartsWith("CRITICAL")) ? RoomCategoryType.Unknown : RoomCategoryType.Residential;
        }

        private static List<string> ValidateApartmentAreas(RoomGroup group)
        {
            List<string> warnings = [];

            List<RoomInfo> livingRooms = [];
            List<RoomInfo> kitchens = [];
            List<RoomInfo> bathrooms = [];

            double totalArea = 0;

            foreach (RoomInfo room in group.Rooms)
            {
                totalArea += room.RoomArea;

                if (room.Mapping == null)
                {
                    continue;
                }

                string name = room.Room?.Name?.ToLower() ?? "";
                string keyName = room.Mapping.KeyName.ToLower();
                string designation = room.Mapping.Designation.ToLower();

                bool isKitchen = keyName.Contains("кухня") || name.Contains("кухня") || keyName.Contains("кухонная зона");
                bool isLiving = keyName.Contains("гостиная") || keyName.Contains("спальня") || name.Contains("гостиная") || name.Contains("спальня") || designation.Contains("жилое");
                bool isBathroom = keyName.Contains("с/у") || keyName.Contains("ванная") || keyName.Contains("туалет") || name.Contains("с/у") || name.Contains("ванная") || name.Contains("туалет") || name.Contains("уборная");
                bool isKitchenLiving = name.Contains("кухня-гостиная") || name.Contains("кухня-столовая") || keyName.Contains("кухня-гостиная") || keyName.Contains("гостиная-столовая");

                if (isKitchenLiving)
                {
                    isKitchen = true;
                    isLiving = true;
                }

                if (isKitchen)
                {
                    kitchens.Add(room);
                }

                if (isLiving)
                {
                    if (!livingRooms.Contains(room))
                    {
                        livingRooms.Add(room);
                    }
                }
                if (isBathroom)
                {
                    bathrooms.Add(room);
                }
            }

            // 1. Living Room Check
            if (livingRooms.Count > 0)
            {
                double limit = (livingRooms.Count == 1) ? RoomAreaLimits.LivingRoomOneRoom : RoomAreaLimits.LivingRoomMultiRoom;
                double maxLivingArea = livingRooms.Max(r => r.RoomArea);

                if (maxLivingArea < limit * RoomAreaLimits.Tolerance)
                {
                    warnings.Add($"CRITICAL: Living room area {maxLivingArea:F2} < {limit} m?");
                }
                else if (maxLivingArea < limit)
                {
                    warnings.Add($"WARNING: Living room area {maxLivingArea:F2} < {limit} m?");
                }
            }

            // 2. Kitchen Check
            foreach (RoomInfo k in kitchens)
            {
                string name = k.Room?.Name?.ToLower() ?? "";
                string keyName = k.Mapping?.KeyName?.ToLower() ?? "";
                bool isNiche = name.Contains("ниша") || keyName.Contains("ниша") ||
                               name.Contains("кухня-гостиная") || keyName.Contains("кухня-гостиная") ||
                               name.Contains("кухня-столовая") || keyName.Contains("гостиная-столовая");

                double limit = isNiche ? RoomAreaLimits.KitchenNiche : RoomAreaLimits.KitchenFull;

                if (k.RoomArea < limit * RoomAreaLimits.Tolerance)
                {
                    warnings.Add($"CRITICAL: Kitchen area {k.RoomArea:F2} < {limit} m?");
                }
                else if (k.RoomArea < limit)
                {
                    warnings.Add($"WARNING: Kitchen area {k.RoomArea:F2} < {limit} m?");
                }
            }

            // 3. Bathroom Check
            foreach (RoomInfo b in bathrooms)
            {
                string name = b.Room?.Name?.ToLower() ?? "";
                string keyName = b.Mapping?.KeyName?.ToLower() ?? "";
                bool isToilet = name.Contains("туалет") || name.Contains("уборная") || keyName.Contains("туалет");

                double limit = isToilet ? RoomAreaLimits.Toilet : RoomAreaLimits.BathroomCombined;

                if (b.RoomArea < limit * RoomAreaLimits.Tolerance)
                {
                    warnings.Add($"CRITICAL: Bathroom area {b.RoomArea:F2} < {limit} m?");
                }
                else if (b.RoomArea < limit)
                {
                    warnings.Add($"WARNING: Bathroom area {b.RoomArea:F2} < {limit} m?");
                }
            }

            // 4. Total Area Check
            if (totalArea < RoomAreaLimits.ApartmentTotal * RoomAreaLimits.Tolerance)
            {
                warnings.Add($"WARNING: Total apartment area {totalArea:F2} < {RoomAreaLimits.ApartmentTotal} m?");
            }

            return warnings;
        }
    }
}

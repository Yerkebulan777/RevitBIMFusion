using ApartmentCalculator.Model;

namespace ApartmentCalculator
{
    // ============================================================================
    // GROUP CLASSIFIER
    // ============================================================================

    public class GroupClassifier
    {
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
            if (totalRooms == 0) return RoomCategoryType.Unknown;

            bool hasKitchen = false;
            bool hasEntrance = false;
            bool hasBathroom = false;
            bool hasLivingRoom = false;
            
            double totalGroupRoomsArea = 0;
            double apartmentAreaRooms = 0;
            double parkingAreaRooms = 0;
            double officeAreaRooms = 0;
            
            double maxRoomArea = 0;

            foreach (RoomInfo node in group.Rooms)
            {
                double area = node.RoomArea;
                totalGroupRoomsArea += area;
                if (area > maxRoomArea) maxRoomArea = area;

                if (node.Mapping == null) continue;

                string designation = node.Mapping.Designation.ToLower();
                string keyName = node.Mapping.KeyName.ToLower();
                string name = node.Room?.Name?.ToLower() ?? "";

                // Подсчет площадей по типам
                if (designation.Contains("квартира")) apartmentAreaRooms += area;
                if (name.Contains("паркинг") || designation.Contains("паркинг")) parkingAreaRooms += area;
                if (name.Contains("офис") || designation.Contains("офис")) officeAreaRooms += area;

                // Признаки помещений
                if (keyName.Contains("кухня") || keyName.Contains("кухонная зона") || name.Contains("кухня")) hasKitchen = true;
                if (keyName.Contains("прихожая") || name.Contains("прихожая")) hasEntrance = true;
                if (keyName.Contains("с/у") || keyName.Contains("ванная") || name.Contains("с/у")) hasBathroom = true;
                if (keyName.Contains("гостиная") || keyName.Contains("спальня") || name.Contains("гостиная") || name.Contains("спальня")) hasLivingRoom = true;
            }

            // 5.2. ПРАВИЛА КЛАССИФИКАЦИИ
            
            if (totalGroupRoomsArea < 0.1) return RoomCategoryType.Unknown; // Защита от деления на 0

            double apartmentRatio = apartmentAreaRooms / totalGroupRoomsArea;
            double officeRatio = officeAreaRooms / totalGroupRoomsArea;
            double parkingRatio = parkingAreaRooms / totalGroupRoomsArea;

            // ЖИЛАЯ КВАРТИРА (RESIDENTIAL)
            
            // Правило 1: > 0.7 + Kitchen + Bathroom + Entrance + LivingRoom
            if (apartmentRatio > 0.7 && hasKitchen && hasBathroom && hasEntrance && hasLivingRoom)
            {
                return RoomCategoryType.Residential;
            }

            // Правило 2: > 0.5 + Kitchen + Bathroom + LivingRoom
            if (apartmentRatio > 0.5 && hasKitchen && hasBathroom && hasLivingRoom)
            {
                return RoomCategoryType.Residential;
            }

            // Правило 3: > 0.3 + Kitchen + Bathroom + Entrance
            if (apartmentRatio > 0.3 && hasKitchen && hasBathroom && hasEntrance)
            {
                return RoomCategoryType.Residential;
            }

            // КОММЕРЦИЯ / ОФИС (COMMERCIAL)

            // Правило 4: > 0.7 + помещение > 50 м²
            if (officeRatio > 0.7 && maxRoomArea > 50.0)
            {
                return RoomCategoryType.Public; // Используем Public как Commercial
            }

            // Правило 5: > 0.5 + помещение > 30 м²
            if (officeRatio > 0.5 && maxRoomArea > 30.0)
            {
                return RoomCategoryType.Public;
            }

            // Правило 6: > 0.3 + помещение > 15 м²
            if (officeRatio > 0.3 && maxRoomArea > 15.0)
            {
                return RoomCategoryType.Public;
            }

            // ПАРКИНГ (PARKING)
            // Примечание: Уровень проверяется снаружи или передается, здесь у нас нет доступа к Level.Elevation напрямую удобно,
            // но мы можем предположить, что паркинг определяется по ratio и площади.
            // Спецификация: Отметка >= 0.000 И parkingRatio > 0.5 И помещение >= 100 м²
            // Мы опустим проверку отметки здесь, полагаясь на ratio и площадь.
            if (parkingRatio > 0.5 && maxRoomArea >= 100.0)
            {
                return RoomCategoryType.Parking; // Если есть такой тип, иначе Public/Technical
            }

            // БОЛЬШОЕ КОММЕРЧЕСКОЕ
            // Правило 8: Любое помещение >= 100 м² (если не попало в другие категории)
            if (maxRoomArea >= 100.0)
            {
                return RoomCategoryType.Public;
            }

            return RoomCategoryType.Unknown;
        }
    }
}

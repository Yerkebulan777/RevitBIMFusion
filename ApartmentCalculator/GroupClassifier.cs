using ApartmentCalculator.Model;

namespace ApartmentCalculator
{
    // ============================================================================
    // GROUP CLASSIFIER
    // ============================================================================

    public class GroupClassifier
    {
        private const double APARTMENT_DESIGNATION_THRESHOLD = 0.7;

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
            if (group.Rooms.Count < 3)
            {
                return RoomCategoryType.Unknown;
            }

            int apartmentRoomsCount = 0;
            bool hasEntrance = false;
            bool hasKitchen = false;
            bool hasBathroom = false;

            foreach (RoomInfo node in group.Rooms)
            {
                if (node.Mapping == null)
                {
                    continue;
                }

                string designation = node.Mapping.Designation.ToLower();
                string keyName = node.Mapping.KeyName.ToLower();

                if (designation.Contains("квартира"))
                {
                    apartmentRoomsCount++;
                }

                if (keyName.Contains("прихожая"))
                {
                    hasEntrance = true;
                }

                if (keyName.Contains("кухня") || keyName.Contains("кухонная зона"))
                {
                    hasKitchen = true;
                }

                if (keyName.Contains("с/у") || keyName.Contains("ванная"))
                {
                    hasBathroom = true;
                }
            }

            double apartmentRatio = (double)apartmentRoomsCount / group.Rooms.Count;

            if (apartmentRatio >= APARTMENT_DESIGNATION_THRESHOLD &&
                hasEntrance && hasKitchen && hasBathroom)
            {
                return RoomCategoryType.Residential;
            }

            int officeRoomsCount = group.Rooms.Count(r =>
                r.Mapping?.Designation.ToLower().Contains("офис") == true);

            return (double)officeRoomsCount / group.Rooms.Count >= 0.5 ? RoomCategoryType.Public : RoomCategoryType.Unknown;
        }
    }
}

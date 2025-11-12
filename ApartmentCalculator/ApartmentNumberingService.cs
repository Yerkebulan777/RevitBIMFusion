using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    // ============================================================================
    // APARTMENT NUMBERING SERVICE
    // ============================================================================

    public class ApartmentNumberingService
    {
        public static void AssignNumbers(List<RoomGroup> groups, XYZ entrancePoint, XYZ stairPoint)
        {
            List<RoomGroup> apartments = [.. groups.Where(g => g.Type == RoomCategoryType.Residential)];

            if (apartments.Count > 0)
            {
                apartments.Sort((a, b) => CompareByClockwise(a, b, entrancePoint, stairPoint));

                int apartmentNumber = 1;
                foreach (RoomGroup apartment in apartments)
                {
                    apartment.ApartmentNumber = apartmentNumber++;
                }
            }
        }

        private static int CompareByClockwise(RoomGroup a, RoomGroup b, XYZ entrancePoint, XYZ stairPoint)
        {
            XYZ center = (entrancePoint + stairPoint) / 2.0;

            double angleA = Math.Atan2(a.Centroid.Y - center.Y, a.Centroid.X - center.X);
            double angleB = Math.Atan2(b.Centroid.Y - center.Y, b.Centroid.X - center.X);

            XYZ toEntrance = (entrancePoint - center).Normalize();
            double entranceAngle = Math.Atan2(toEntrance.Y, toEntrance.X);

            angleA = NormalizeAngle(angleA - entranceAngle);
            angleB = NormalizeAngle(angleB - entranceAngle);

            return angleA.CompareTo(angleB);
        }

        private static double NormalizeAngle(double angle)
        {
            while (angle < 0)
            {
                angle += 2 * Math.PI;
            }

            while (angle >= 2 * Math.PI)
            {
                angle -= 2 * Math.PI;
            }

            return angle;
        }
    }
}

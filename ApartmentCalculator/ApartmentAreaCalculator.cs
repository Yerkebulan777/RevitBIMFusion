using ApartmentCalculator.Model;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator
{
    /// <summary>
    /// Калькулятор площадей квартир
    /// </summary>
    public class ApartmentAreaCalculator(ILogger logger)
    {
        private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        private const double SQFT_TO_SQM = 0.09290304; // Квадратные футы в квадратные метры
        private const double AREA_THRESHOLD = 0.5; // Минимальная площадь помещения в квадратных футах
        private const int rounding = 2; // Точность округления

        /// <summary>
        /// Обработка помещений и группировка их в квартиры
        /// </summary>
        public Dictionary<string, ApartmentInfo> ProcessRooms(List<RoomInfo> roomInfos)
        {
            Dictionary<string, ApartmentInfo> apartments = [];

            for (int idx = 0; idx < roomInfos.Count; idx++)
            {
                RoomInfo roomInfo = roomInfos[idx];
                Room room = roomInfo.Instance;
                double area = room.Area;

                if (area > AREA_THRESHOLD)
                {
                    string roomNumber = GetRoomNumber(room);

                    if (!apartments.TryGetValue(roomNumber, out ApartmentInfo apartment))
                    {
                        apartment = new ApartmentInfo(roomNumber);
                        apartments[roomNumber] = apartment;
                    }

                    AccumulateApartmentArea(roomInfo, area, ref apartment);

                    apartment.ApartmentRooms.Add(roomInfo);
                }
            }

            return apartments;
        }


        private void AccumulateApartmentArea(RoomInfo roomInfo, double area, ref ApartmentInfo apartment)
        {
            RoomCategoryType roomType = roomInfo.RoomCategory;

            double coefficient = roomInfo.RoomCoefficient;
            double roundAreaSqm = Math.Round(area * SQFT_TO_SQM, rounding);
            double areaWithCoeff = Math.Round(coefficient * roundAreaSqm, rounding);

            switch (roomType)
            {
                case RoomCategoryType.Residential:
                    apartment.LivingArea += roundAreaSqm;
                    apartment.TotalArea += roundAreaSqm;
                    apartment.RoomCount++;
                    break;

                case RoomCategoryType.Service:
                    apartment.TotalArea += roundAreaSqm;
                    break;
            }

            apartment.TotalAreaWithCoeff += areaWithCoeff;
            roomInfo.RoomAreaWithCoeff = areaWithCoeff;
            roomInfo.RoomCoefficient = coefficient;
            roomInfo.RoomArea = roundAreaSqm;
        }


        private string GetRoomNumber(Room room)
        {
            if (string.IsNullOrEmpty(room.Number))
            {
                _logger.LogDebug("Номер не задан: {RoomName} ({LevelName})", room.Name, room.Level.Name);
                throw new InvalidOperationException($"Номер не задан: {room.Name} ({room.Level.Name})");
            }

            return room.Number;
        }
    }
}

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public enum RoomType
    {
        LivingRoom = 1,      // Жилая комната
        ServiceRoom = 2,     // Вспомогательное помещение (кухня, коридор)
        Balcony = 3,         // Балкон/лоджия (коэффициент 0.5)
        Terrace = 4,         // Терраса (коэффициент 0.3)
        Excluded = 5         // Исключаемая площадь (коэффициент 0)
    }

    /// <summary>
    /// Калькулятор площадей квартир
    /// </summary>
    public sealed class ApartmentAreaCalculator(int roundingPrecision = 2)
    {
        private readonly int rounding = roundingPrecision;
        private const double SQFT_TO_SQM = 0.09290304;  // Коэффициент перевода кв.футов в кв.метры
        private const double MIN_AREA_THRESHOLD = 0.01;   // Минимальная площадь для учета помещения 

        /// <summary>
        /// Обработать помещения и рассчитать площади квартир (использует округление экземпляра)
        /// </summary>
        public List<RoomInfo> ProcessRooms(List<Room> rooms)
        {
            return ProcessRoomsInternal(rooms, rounding);
        }

        /// <summary>
        /// Обработать помещения и рассчитать площади квартир (c заданной точностью округления)
        /// Сигнатура добавлена для обратной совместимости с существующими вызовами.
        /// </summary>
        public List<RoomInfo> ProcessRooms(List<Room> rooms, int roundingPrecision)
        {
            return ProcessRoomsInternal(rooms, roundingPrecision);
        }

        // Внутренняя реализация в один проход
        private List<RoomInfo> ProcessRoomsInternal(List<Room> rooms, int roundingPrecision)
        {
            // Хранилища: агрегаты по квартирам и список комнат по каждой квартире
            Dictionary<string, List<RoomInfo>> apartmentRooms = [];
            Dictionary<string, ApartmentInfo> apartments = [];

            List<RoomInfo> outputRooms = [];

            for (int idx = 0; idx < rooms.Count; idx++)
            {
                Room room = rooms[idx];

                double area = Math.Round(GetRoomArea(room) * SQFT_TO_SQM, roundingPrecision);

                if (area > MIN_AREA_THRESHOLD)
                {
                    RoomType roomType = GetRoomType(room);
                    string roomNumber = GetRoomNumber(room);
                    double coefficient = GetCoefficient(roomType);
                    double areaWithCoeff = Math.Round(coefficient * area, roundingPrecision);

                    if (!apartments.TryGetValue(roomNumber, out ApartmentInfo apartment))
                    {
                        apartment = new ApartmentInfo(roomNumber);
                        apartments[roomNumber] = apartment;
                        apartmentRooms[roomNumber] = [];
                    }

                    AccumulateApartmentArea(area, roomType, apartment);

                    apartment.AreaWithCoeff += areaWithCoeff;

                    // Формируем информацию по помещению
                    RoomInfo roomInfo = new()
                    {
                        Room = room,
                        RoomId = $"{roomNumber}_{(int)roomType}",
                        ApartmentRoomCount = apartment.RoomCount,
                        ApartmentAreaWithCoeff = apartment.AreaWithCoeff,
                        ApartmentLivingArea = apartment.LivingArea,
                        ApartmentTotalArea = apartment.TotalArea,
                        RoomCoefficient = coefficient,
                        RoomAreaWithCoeff = areaWithCoeff,
                        RoomArea = area
                    };

                    outputRooms.Add(roomInfo);
                    apartmentRooms[roomNumber].Add(roomInfo);

                    List<RoomInfo> roomsOfApartment = apartmentRooms[roomNumber];

                    foreach (RoomInfo rInfo in roomsOfApartment)
                    {
                        rInfo.ApartmentRoomCount = apartment.RoomCount;
                        rInfo.ApartmentAreaWithCoeff = apartment.AreaWithCoeff;
                        rInfo.ApartmentLivingArea = apartment.LivingArea;
                        rInfo.ApartmentTotalArea = apartment.TotalArea;
                    }
                }
            }

            return outputRooms;
        }

        private static void AccumulateApartmentArea(double area, RoomType roomType, ApartmentInfo apartment)
        {
            switch (roomType)
            {
                case RoomType.LivingRoom:
                    apartment.RoomCount++;
                    apartment.LivingArea += area;
                    apartment.TotalArea += area;
                    break;

                case RoomType.ServiceRoom:
                    apartment.TotalArea += area;
                    break;
            }
        }

        private string GetRoomNumber(Room room)
        {
            return room.Number ?? "Unknown";
        }

        private RoomType GetRoomType(Room room)
        {
            Parameter roomTypeParam = room.LookupParameter("Тип помещения");

            if (roomTypeParam != null && roomTypeParam.HasValue)
            {
                int typeValue = roomTypeParam.AsInteger();
                return (RoomType)typeValue;
            }

            return RoomType.ServiceRoom; // Тип по умолчанию
        }

        private double GetRoomArea(Room room)
        {
            return room.Area;
        }

        private double GetCoefficient(RoomType roomType)
        {
            return roomType switch
            {
                RoomType.Balcony => 0.5,
                RoomType.Terrace => 0.3,
                RoomType.Excluded => 0.0,
                _ => 1.0
            };
        }

    }
}
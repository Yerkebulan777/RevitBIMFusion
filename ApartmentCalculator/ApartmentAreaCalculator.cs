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
    public sealed class ApartmentAreaCalculator
    {
        private const double SQFT_TO_SQM = 0.09290304;  // Коэффициент перевода кв.футов в кв.метры
        private const double MIN_AREA_THRESHOLD = 0.01;   // Минимальная площадь для учета помещения 

        private readonly int _roundingPrecision;

        public ApartmentAreaCalculator(int roundingPrecision = 2)
        {
            _roundingPrecision = roundingPrecision;
        }

        /// <summary>
        /// Получить коэффициент для типа помещения
        /// </summary>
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

        /// <summary>
        /// Обработать помещения и рассчитать площади квартир
        /// </summary>
        public List<RoomInfo> ProcessRooms(List<Room> rooms, List<string> roomNumbers, List<int> roomTypes, int rounding = 2)
        {
            // Словарь для хранения информации о квартирах
            Dictionary<string, ApartmentInfo> apartments = [];

            // Списки для хранения промежуточных данных
            List<double> roomAreas = [];
            List<double> roomCoefficients = [];
            List<double> roomAreasWithCoeff = [];

            // Первый проход - группировка помещений по квартирам и расчет площадей
            for (int idx = 0; idx < rooms.Count; idx++)
            {
                if (rooms[idx] is Room room)
                {
                    string roomNumber = roomNumbers[idx];
                    RoomType roomType = (RoomType)roomTypes[idx];

                    // Получаем площадь помещения
                    double area = Math.Round(GetRoomArea(room) * SQFT_TO_SQM, rounding);

                    double coefficient = GetCoefficient(roomType);
                    double areaWithCoeff = Math.Round(coefficient * area, rounding);

                    // Сохраняем данные о помещении
                    roomAreas.Add(area);
                    roomCoefficients.Add(coefficient);
                    roomAreasWithCoeff.Add(areaWithCoeff);

                    // Обрабатываем только помещения с площадью больше порога
                    if (area > MIN_AREA_THRESHOLD)
                    {
                        if (!apartments.ContainsKey(roomNumber))
                        {
                            // Создаем новую квартиру
                            apartments[roomNumber] = new ApartmentInfo(roomNumber);
                        }

                        ApartmentInfo apartment = apartments[roomNumber];

                        // Обновляем данные квартиры в зависимости от типа помещения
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

                        // Общая площадь с коэффициентами всегда обновляется
                        apartment.AreaWithCoeff += areaWithCoeff;
                    }
                }
            }

            // Второй проход - формирование выходных данных
            List<RoomInfo> outputRooms = [];

            for (int idx = 0; idx < rooms.Count; idx++)
            {
                if (rooms[idx] is not Room room)
                {
                    continue;
                }

                string roomNumber = roomNumbers[idx];
                int roomType = roomTypes[idx];

                // Проверяем, что помещение принадлежит квартире и имеет площадь
                if (apartments.ContainsKey(roomNumber) && GetRoomArea(room) > 0)
                {
                    ApartmentInfo apartment = apartments[roomNumber];

                    RoomInfo roomInfo = new()
                    {
                        Room = room,
                        RoomId = $"{roomNumber}_{roomType}",
                        ApartmentRoomCount = apartment.RoomCount,
                        ApartmentTotalAreaWithCoeff = apartment.AreaWithCoeff,
                        ApartmentLivingArea = apartment.LivingArea,
                        ApartmentTotalArea = apartment.TotalArea,
                        RoomCoefficient = roomCoefficients[idx],
                        RoomAreaWithCoeff = roomAreasWithCoeff[idx],
                        RoomArea = roomAreas[idx]
                    };

                    outputRooms.Add(roomInfo);
                }
            }

            return outputRooms;
        }

        /// <summary>
        /// Метод для развертывания элемента Revit (заглушка)
        /// В реальном коде здесь будет обращение к Revit API
        /// </summary>
        private dynamic UnwrapElement(dynamic element)
        {
            // Этот метод больше не нужен при прямой работе с Revit API
            return element;
        }

        /// <summary>
        /// Получить площадь помещения
        /// </summary>
        private double GetRoomArea(Room room)
        {
            // Прямое обращение к свойству Area объекта Revit
            return room.Area;
        }
    }
}}
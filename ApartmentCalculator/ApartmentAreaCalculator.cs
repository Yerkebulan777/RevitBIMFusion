using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using System.Diagnostics;

namespace ApartmentCalculator
{
    public enum RoomType
    {
        Unknown = 0,
        LivingRoom = 1,      // Жилая комната
        ServiceRoom = 2,     // Вспомогательное помещение (кухня, коридор)
        Balcony = 3,         // Балкон/лоджия (коэффициент 0.5)
        Terrace = 4,         // Терраса (коэффициент 0.3)
        Excluded = 5         // Исключаемая площадь (коэффициент 0)
    }


    public sealed class ApartmentAreaCalculator(string paramname, int roundingPrecision = 2)
    {
        private readonly string ParameterName = paramname;
        private readonly int rounding = roundingPrecision;
        private const double MIN_AREA_THRESHOLD = 0.001;   // Минимальная площадь для учета помещения 
        private const double SQFT_TO_SQM = 0.09290304;  // Коэффициент перевода кв.футов в кв.метры

        public Dictionary<string, ApartmentInfo> ProcessRooms(List<Room> rooms)
        {
            Dictionary<string, ApartmentInfo> apartments = [];

            for (int idx = 0; idx < rooms.Count; idx++)
            {
                Room room = rooms[idx];

                double area = GetRoomArea(room);

                if (area > MIN_AREA_THRESHOLD)
                {
                    string roomNumber = GetRoomNumber(room);

                    if (!apartments.TryGetValue(roomNumber, out ApartmentInfo apartment))
                    {
                        apartment = new ApartmentInfo(roomNumber);
                        apartments[roomNumber] = apartment;
                    }

                    RoomMapItem roomInfo = AccumulateApartmentArea(room, area, ref apartment);

                    apartment.ApartmentRooms.Add(roomInfo);
                }
            }

            return apartments;
        }

        private RoomMapItem AccumulateApartmentArea(Room room, double area, ref ApartmentInfo apartment)
        {
            RoomType roomType = GetRoomType(room);
            double coefficient = GetCoefficient(roomType);
            double roundAreaSqm = Math.Round(area * SQFT_TO_SQM, rounding);
            double areaWithCoeff = Math.Round(coefficient * roundAreaSqm, rounding);

            apartment.TotalAreaWithCoeff += areaWithCoeff;

            switch (roomType)
            {
                case RoomType.LivingRoom:
                    apartment.RoomCount++;
                    apartment.LivingArea += roundAreaSqm;
                    apartment.TotalArea += roundAreaSqm;
                    break;

                case RoomType.ServiceRoom:
                    apartment.TotalArea += roundAreaSqm;
                    break;
            }

            RoomMapItem roomInfo = new(room)
            {
                RoomAreaWithCoeff = areaWithCoeff,
                RoomCoefficient = coefficient,
                RoomArea = roundAreaSqm
            };

            return roomInfo;
        }

        private string GetRoomNumber(Room room)
        {
            if (string.IsNullOrEmpty(room.Number))
            {
                Debug.WriteLine($"Номер не задан: {room.Name} ({room.Level.Name})");
                throw new InvalidOperationException($"Номер не задан: {room.Name} ({room.Level.Name})");
            }

            return room.Number;
        }

        private RoomType GetRoomType(Room room)
        {
            Parameter roomTypeParam = room.LookupParameter(ParameterName);

            if (roomTypeParam is null)
            {
                Debug.WriteLine($"{ParameterName} параметр не найден ({room.Name} - {room.Level.Name})");
                throw new InvalidOperationException($"{ParameterName} не найден ({room.Name} - {room.Level.Name})");
            }

            if (!roomTypeParam.HasValue)
            {
                Debug.WriteLine($"{ParameterName} параметр не задан ({room.Name} - {room.Level.Name})");
                throw new InvalidOperationException($"{ParameterName} не задан ({room.Name} - {room.Level.Name})");
            }

            if (roomTypeParam.StorageType != StorageType.Integer)
            {
                Debug.WriteLine($"Неверный тип параметра {ParameterName} ({room.Name} - {room.Level.Name})");
                throw new InvalidOperationException($"Неверный тип {ParameterName} ({room.Name} - {room.Level.Name})");
            }

            return (RoomType)roomTypeParam.AsInteger();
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
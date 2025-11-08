using Autodesk.Revit.DB.Architecture;
using System.Diagnostics;

namespace ApartmentCalculator
{

    public enum ApartmentRoomType
    {
        Unknown = 0,         // Неизвестно
        LivingRoom = 1,      // Жилая комната
        ServiceRoom = 2,     // Вспомогательное помещение (кухня, коридор)
        Balcony = 3,         // Балкон/лоджия (коэффициент 0.5)
        Terrace = 4,         // Терраса (коэффициент 0.3)
        Excluded = 5         // Исключаемая площадь (коэффициент 0)
    }


    public sealed class ApartmentAreaCalculator(int rounding = 2)
    {
        private readonly int rounding = rounding;
        private const double AREA_THRESHOLD = 0.001;   // Минимальная площадь для учета помещения 
        private const double SQFT_TO_SQM = 0.09290304;  // Коэффициент перевода кв.футов в кв.метры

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
            ApartmentRoomType roomType = GetRoomType(roomInfo);

            double coefficient = GetRoomCoefficient(roomType);
            double roundAreaSqm = Math.Round(area * SQFT_TO_SQM, rounding);
            double areaWithCoeff = Math.Round(coefficient * roundAreaSqm, rounding);

            switch (roomType)
            {
                case ApartmentRoomType.LivingRoom:
                    apartment.RoomCount++;
                    apartment.LivingArea += roundAreaSqm;
                    apartment.TotalArea += roundAreaSqm;
                    break;

                case ApartmentRoomType.ServiceRoom:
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
                Debug.WriteLine($"Номер не задан: {room.Name} ({room.Level.Name})");
                throw new InvalidOperationException($"Номер не задан: {room.Name} ({room.Level.Name})");
            }

            return room.Number;
        }

        private ApartmentRoomType GetRoomType(RoomInfo roomInfo)
        {
            

            throw new NotImplementedException();
        }

        private double GetRoomCoefficient(ApartmentRoomType type)
        {
            return type switch
            {
                ApartmentRoomType.Balcony => 0.5,
                ApartmentRoomType.Terrace => 0.3,
                ApartmentRoomType.Excluded => 0.0,
                _ => 1.0
            };
        }



    }
}
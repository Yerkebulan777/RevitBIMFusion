using System.Collections.Generic;

namespace ApartmentCalculator
{
    public record ApartmentInfo
    {
        public readonly string ApartmentNumber;
        public ApartmentInfo(string apartmentNumber)
        {
            ApartmentNumber = apartmentNumber;
        }

        public double TotalAreaWithCoeff { get; set; }
        public double LivingArea { get; set; }
        public double TotalArea { get; set; }
        public int RoomCount { get; set; }

        // Коллекция помещений квартиры
        public List<RoomInfo> ApartmentRooms { get; } = new();
    }



}
namespace ApartmentCalculator.Model
{
    public record ApartmentInfo
    {
        public readonly int ApartmentNumberInt;
        public readonly string ApartmentNumber;
        public ApartmentInfo(string apartmentNumber)
        {
            ApartmentNumber = apartmentNumber;

            if (!int.TryParse(apartmentNumber, out ApartmentNumberInt))
            {
                throw new ArgumentException("Apartment number is not a valid", nameof(apartmentNumber));
            }
        }

        public double TotalAreaWithCoeff { get; set; }
        public double LivingArea { get; set; }
        public double TotalArea { get; set; }
        public int RoomCount { get; set; }

        // Коллекция помещений квартиры
        public List<RoomInfo> ApartmentRooms { get; } = new();
    }



}
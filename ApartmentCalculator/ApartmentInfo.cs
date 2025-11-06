namespace ApartmentCalculator
{
    /// <summary>
    /// Информация о квартире и её площадях
    /// </summary>
    public record ApartmentInfo
    {
        public string ApartmentNumber { get; set; }     // Номер квартиры
        public double AreaWithCoeff { get; set; }       // Общая площадь с коэффициентами
        public double LivingArea { get; set; }          // Жилая площадь
        public double TotalArea { get; set; }           // Полная площадь без коэффициентов
        public int RoomCount { get; set; }              // Количество жилых комнат

        public ApartmentInfo(string apartmentNumber)
        {
            ApartmentNumber = apartmentNumber;
            RoomCount = 0;
            AreaWithCoeff = 0;
            LivingArea = 0;
            TotalArea = 0;
        }
    }
}
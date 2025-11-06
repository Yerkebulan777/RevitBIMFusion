namespace ApartmentCalculator
{
    /// <summary>
    /// Информация о помещении с расчетными данными
    /// </summary>
    public record RoomInfo
    {
        public object? Room { get; set; }                // Оригинальный объект помещения
        public string? RoomId { get; set; }              // ID в формате "НомерКвартиры_ТипПомещения"
        public int ApartmentRoomCount { get; set; }     // Количество комнат в квартире
        public double ApartmentTotalAreaWithCoeff { get; set; }
        public double ApartmentLivingArea { get; set; }
        public double ApartmentTotalArea { get; set; }
        public double RoomCoefficient { get; set; }     // Коэффициент для помещения
        public double RoomAreaWithCoeff { get; set; }   // Площадь помещения с коэффициентом
        public double RoomArea { get; set; }            // Исходная площадь помещения
    }
}
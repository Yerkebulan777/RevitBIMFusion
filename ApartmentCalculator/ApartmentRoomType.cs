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
}
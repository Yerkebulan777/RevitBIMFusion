namespace SiteLayout.Models
{
    /// <summary>
    /// Класс с константами для наименований параметров
    /// </summary>
    public static class ParameterConstants
    {
        // Параметры, связанные с участком
        public const string LandAreaParameterName = "Площадь земельного участка";
        public const string SiteAreaParameterName = "Площадь участка";
        
        // Параметры, связанные с этажами и высотой
        public const string TotalFloorsParameterName = "Этажность";
        public const string ParapetHeightParameterName = "Высота парапета";
        public const string FirstFloorHeightParameterName = "Высота 1 этаж";
        public const string TypicalFloorHeightParameterName = "Высота типовой этаж";
        
        // Параметры, связанные с площадью здания
        public const string TotalBuildingAreaParameterName = "Общая площадь здания";
    }
}
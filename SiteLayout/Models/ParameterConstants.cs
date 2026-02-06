namespace SiteLayout.Models
{
    /// <summary>
    /// Класс с константами для наименований параметров
    /// </summary>
    public static class ParameterConstants
    {
        // Параметры, связанные с этажами и высотой
        public const string TotalFloorsParam = "Этажность";
        public const string ParapetHeightParam = "Высота парапета";
        public const string FirstFloorHeightParam = "Высота 1 этаж";
        public const string TypicalFloorHeightParam = "Высота типовой этаж";

        // Параметры, связанные с площадью и объёмом здания
        public const string TotalBuildingAreaParam = "Общая площадь здания";
        public const string BuildingVolumeParam = "Строительный объем";

        // Параметры реализуемых площадей (Type параметры)
        public const string TypicalFloorSaleableAreaParam = "Реализуемая площадь типового этажа";
        public const string BuiltInCommercialAreaParam = "Реализуемая встроенная площадь коммерции";
        public const string AttachedCommercialAreaParam = "Реализуемая пристроенная площадь коммерции";

        // Параметры, связанные с участком
        public const string LandAreaParameterName = "Площадь земельного участка";
        public const string SiteAreaParameterName = "Площадь земельного участка";

        // Параметр реализуемой плотности
        public const string SaleableDensityParam = "Реализуемая плотность здания";

        // Маркер: семейство создано программно из линий
        public const string CreatedFromLinesParam = "Создано из линий";
    }



}

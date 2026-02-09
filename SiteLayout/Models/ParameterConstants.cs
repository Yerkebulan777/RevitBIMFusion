using Autodesk.Revit.DB;
using RevitUtils.Models;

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

        // Общие параметры проекта (shared parameters), привязанные к категории "Формы"
        public const string SaleableApartmentAreaParam = "Реализуемая площадь квартир";
        public const string SaleableCommercialAreaParam = "Реализуемая площадь коммерции";
        public const string TotalSaleableAreaParam = "Общая реализуемая площадь";

        /// <summary>
        /// Описания общих параметров проекта для привязки к категории "Формы" (OST_Mass)
        /// в группе "Результаты расчета".
        /// </summary>
        public static IReadOnlyList<SharedParameterDescriptor> ProjectSharedParameters { get; } =
        [
            new SharedParameterDescriptor(
                BuildingVolumeParam,
                new Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567801"),
                SpecTypeId.Volume,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableApartmentAreaParam,
                new Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567802"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableCommercialAreaParam,
                new Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567803"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                TotalSaleableAreaParam,
                new Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567804"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableDensityParam,
                new Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567805"),
                SpecTypeId.Number,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),
        ];
    }
}

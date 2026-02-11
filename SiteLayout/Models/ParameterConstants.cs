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

        // Параметр площади земельного участка (family param + global param)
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
                TotalBuildingAreaParam,
                new Guid("0FA8F9D0-0E40-4CF9-9AD6-5A33D2DA5C8E"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                BuildingVolumeParam,
                new Guid("D3187975-01C0-4746-8583-CF1CBFED6F6B"),
                SpecTypeId.Volume,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableApartmentAreaParam,
                new Guid("17CED739-C619-4BAD-B54A-138E5205C333"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableCommercialAreaParam,
                new Guid("D6C444F9-BA31-4429-BC2C-E6E7128992F7"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                TotalSaleableAreaParam,
                new Guid("1CF0EAC0-651B-4062-9BA1-C620BD6270D3"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableDensityParam,
                new Guid("38AD3782-6A57-4C05-B945-AB76228BE4FA"),
                SpecTypeId.Number,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass,
                IsInstance: true),
        ];
    }
}

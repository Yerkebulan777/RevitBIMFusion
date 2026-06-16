using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace SiteLayout.Models
{
    /// <summary>
    /// Константы наименований параметров.
    /// </summary>
    public static class ParameterConstants
    {
        // Параметры этажности и высот.
        public const string TotalFloorsParam = "Этажность";
        public const string ParapetHeightParam = "Высота парапета";
        public const string FirstFloorHeightParam = "Высота 1 этаж";
        public const string TypicalFloorHeightParam = "Высота типовой этаж";

        // Параметры площади и объема здания.
        public const string BuildingVolumeParam = "Строительный объем";
        public const string FootprintAreaParam = "Площадь застройки";
        public const string TotalBuildingAreaParam = "Общая площадь здания";
        public const string OverallDensityParam = "Общая плотность";

        // Параметр площади участка (параметр семейства + глобальный параметр).
        public const string SiteAreaParameterName = "Площадь земельного участка";

        // Параметры реализуемых площадей (типовые параметры).
        public const string TypicalFloorSaleableAreaParam = "Реализуемая площадь типового этажа";
        public const string SaleableBuiltInCommercialAreaParam = "Реализуемая встроенная площадь коммерции";
        public const string SaleableAttachedCommercialAreaParam = "Реализуемая пристроенная площадь коммерции";
        public const string SaleableCommercialAreaParam = "Реализуемая площадь коммерции";
        public const string SaleableApartmentAreaParam = "Реализуемая площадь квартир";
        public const string TotalSaleableAreaParam = "Общая реализуемая площадь";

        public const string SaleableDensityParam = "Реализуемая плотность здания";

        public const string CreatedFromLinesParam = "Создано из линий";

        public const string TotalSaleableAreaFormula = SaleableApartmentAreaParam + " + " + SaleableCommercialAreaParam;
        public const string SaleableDensityFormula = "if(" + TotalSaleableAreaParam + " > 0, " + SiteAreaParameterName + " / " + TotalSaleableAreaParam + ", 0)";

        /// <summary>
        /// Контракт параметров семейства формы (Family Parameters, не shared).
        /// </summary>
        public static IReadOnlyList<FamilyParameterDescriptor> FamilyParameters { get; } =
        [
            new FamilyParameterDescriptor(
                TotalFloorsParam,
                SpecTypeId.Int.Integer,
                GroupTypeId.Data,
                IsInstance: false),

            new FamilyParameterDescriptor(
                ParapetHeightParam,
                SpecTypeId.Length,
                GroupTypeId.Data,
                IsInstance: false),

            new FamilyParameterDescriptor(
                FirstFloorHeightParam,
                SpecTypeId.Length,
                GroupTypeId.Data,
                IsInstance: false),

            new FamilyParameterDescriptor(
                TypicalFloorHeightParam,
                SpecTypeId.Length,
                GroupTypeId.Data,
                IsInstance: false),

            new FamilyParameterDescriptor(
                SiteAreaParameterName,
                SpecTypeId.Area,
                GroupTypeId.Data,
                IsInstance: false),

            new FamilyParameterDescriptor(
                TypicalFloorSaleableAreaParam,
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                IsInstance: false),

            new FamilyParameterDescriptor(
                SaleableBuiltInCommercialAreaParam,
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                IsInstance: false),

            new FamilyParameterDescriptor(
                SaleableAttachedCommercialAreaParam,
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                IsInstance: false),

            new FamilyParameterDescriptor(
                CreatedFromLinesParam,
                SpecTypeId.Boolean.YesNo,
                GroupTypeId.Data,
                IsInstance: false),
        ];

        /// <summary>
        /// Описания общих параметров проекта для привязки к категории "Формы" (OST_Mass)
        /// в группе "Результаты расчета".
        /// </summary>
        public static IReadOnlyList<SharedParameterDescriptor> ProjectSharedParameters { get; } =
        [
            new SharedParameterDescriptor(
                FootprintAreaParam,
                new Guid("7C3A1B9E-D4F2-4E8A-B6C5-3F9D2A1E7B4C"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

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
                SaleableBuiltInCommercialAreaParam,
                new Guid("A1B2C3D4-E5F6-4A7B-8C9D-0E1F2A3B4C5D"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableAttachedCommercialAreaParam,
                new Guid("B2C3D4E5-F6A7-4B8C-9D0E-1F2A3B4C5D6E"),
                SpecTypeId.Area,
                GroupTypeId.AnalysisResults,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                TotalSaleableAreaParam,
                new Guid("1CF0EAC0-651B-4062-9BA1-C620BD6270D3"),
                SpecTypeId.Area,
                GroupTypeId.Data,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                SaleableDensityParam,
                new Guid("38AD3782-6A57-4C05-B945-AB76228BE4FA"),
                SpecTypeId.Number,
                GroupTypeId.Data,
                BuiltInCategory.OST_Mass),

            new SharedParameterDescriptor(
                OverallDensityParam,
                new Guid("E5D4C3B2-A1F0-4987-8765-4B3C2D1E0F9A"),
                SpecTypeId.Number,
                GroupTypeId.Data,
                BuiltInCategory.OST_Mass),
        ];

        public sealed record FamilyParameterDescriptor(
            string Name,
            ForgeTypeId SpecTypeId,
            ForgeTypeId GroupTypeId,
            bool IsInstance = false);
    }
}

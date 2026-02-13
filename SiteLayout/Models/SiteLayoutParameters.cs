namespace SiteLayout.Models;

public sealed class SiteLayoutParameters
{
    /// <summary>
    /// Высота первого этажа в миллиметрах
    /// </summary>
    public double FirstFloorHeightMm { get; set; } = 4200;

    /// <summary>
    /// Высота типового этажа в миллиметрах
    /// </summary>
    public double TypicalFloorHeightMm { get; set; } = 3300;

    /// <summary>
    /// Общая этажность (включая 1 этаж)
    /// </summary>
    public int TotalFloorsCount { get; set; } = 10;

    /// <summary>
    /// Высота парапета в миллиметрах
    /// </summary>
    public double ParapetHeightMm { get; set; } = 1200;

    /// <summary>
    /// Площадь застройки (пятно здания) в квадратных метрах
    /// </summary>
    public double FootprintAreaMeterSq { get; set; } = 0.0;

    /// <summary>
    /// Общая площадь здания в квадратных метрах (Площадь застройки × Этажность)
    /// </summary>
    public double TotalBuildingAreaMeterSq => FootprintAreaMeterSq * TotalFloorsCount;

    /// <summary>
    /// Реализуемая площадь типового этажа в квадратных метрах
    /// </summary>
    public double TypicalFloorSaleableAreaSqM { get; set; } = 0.0;

    /// <summary>
    /// Реализуемая встроенная площадь коммерции в квадратных метрах
    /// </summary>
    public double SaleableBuiltInCommercialAreaSqM { get; set; } = 0.0;

    /// <summary>
    /// Реализуемая пристроенная площадь коммерции в квадратных метрах
    /// </summary>
    public double SaleableAttachedCommercialAreaSqM { get; set; } = 0.0;

    /// <summary>
    /// Реализуемая площадь коммерции (встроенная + пристроенная) в квадратных метрах
    /// </summary>
    public double SaleableCommercialAreaSqM => SaleableBuiltInCommercialAreaSqM + SaleableAttachedCommercialAreaSqM;

    /// <summary>
    /// Флаг: семейство создано из линий (автоматически)
    /// </summary>
    public bool IsCreatedFromLines { get; set; } = false;

    /// <summary>
    /// Общая высота здания в миллиметрах
    /// </summary>
    public double TotalHeightMm => ParapetHeightMm + FirstFloorHeightMm + (TypicalFloorHeightMm * (TotalFloorsCount - 1));

}

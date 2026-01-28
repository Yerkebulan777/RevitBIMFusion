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
    /// Удалять существующие уровни (кроме отметки 0.000)
    /// </summary>
    public bool DeleteExistingLevels { get; set; } = true;

    /// <summary>
    /// Общая высота здания в миллиметрах
    /// </summary>
    public double TotalHeightMm => ParapetHeightMm + FirstFloorHeightMm + (TypicalFloorHeightMm * (TotalFloorsCount - 1));

    public double TotalBuildingArea { get; internal set; }
}

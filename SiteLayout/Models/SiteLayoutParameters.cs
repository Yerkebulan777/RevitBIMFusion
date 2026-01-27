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
    /// Количество типовых этажей
    /// </summary>
    public int TypicalFloorsCount { get; set; } = 9;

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
    public double TotalHeightMm => FirstFloorHeightMm + (TypicalFloorHeightMm * (TypicalFloorsCount - 1)) + ParapetHeightMm;
}

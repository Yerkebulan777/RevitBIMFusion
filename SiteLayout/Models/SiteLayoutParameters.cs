namespace SiteLayout.Models;

public class SiteLayoutParameters
{
    /// <summary>
    /// Высота первого этажа в миллиметрах (по умолчанию 4200 мм)
    /// </summary>
    public double FirstFloorHeightMm { get; set; } = 3600;

    /// <summary>
    /// Высота типового этажа в миллиметрах (по умолчанию 3300 мм)
    /// </summary>
    public double TypicalFloorHeightMm { get; set; } = 3300;

    /// <summary>
    /// Количество типовых этажей (по умолчанию 9)
    /// </summary>
    public int TypicalFloorsCount { get; set; } = 9;

    /// <summary>
    /// Высота парапета в миллиметрах (по умолчанию 1200 мм)
    /// </summary>
    public double ParapetHeightMm { get; set; } = 1200;

    /// <summary>
    /// Удалять существующие уровни (кроме отметки 0.000)
    /// </summary>
    public bool DeleteExistingLevels { get; set; } = true;

    /// <summary>
    /// Общая высота здания в миллиметрах
    /// </summary>
    public double TotalHeightMm => FirstFloorHeightMm + (TypicalFloorHeightMm * TypicalFloorsCount) + ParapetHeightMm;
}

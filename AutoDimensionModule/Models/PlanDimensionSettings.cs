namespace AutoDimensionModule.Models;

/// <summary>Настройки команды, сохраняемые между запусками в XML-файле.</summary>
public sealed class PlanDimensionSettings
{
    public string HorizontalDimensionTypeName { get; set; } = string.Empty;

    public string VerticalDimensionTypeName { get; set; } = string.Empty;

    public static PlanDimensionSettings FromOptions(Core.PlanDimensionOptions options)
        => new()
        {
            HorizontalDimensionTypeName = options.HorizontalDimensionType.Name,
            VerticalDimensionTypeName = options.VerticalDimensionType.Name,
        };
}

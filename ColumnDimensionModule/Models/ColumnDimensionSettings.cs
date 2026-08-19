using System.Globalization;

namespace ColumnDimensionModule.Models;

/// <summary>Настройки команды, сохраняемые между запусками в XML-файле.</summary>
public sealed class ColumnDimensionSettings
{
    public bool DimensionVisibleInView { get; set; } = true;

    public string SelectedDimensionTypeName { get; set; } = string.Empty;

    public bool FirstRowEnabled { get; set; } = true;

    public string FirstRowIndentMm { get; set; } = "700";

    public bool SecondRowEnabled { get; set; } = true;

    public string SecondRowIndentMm { get; set; } = "1400";

    public static ColumnDimensionSettings FromOptions(Core.ColumnDimensionOptions options)
        => new()
        {
            DimensionVisibleInView = options.DimensionVisibleInView,
            SelectedDimensionTypeName = options.DimensionType.Name,
            FirstRowEnabled = options.FirstRowEnabled,
            FirstRowIndentMm = options.FirstRowIndentMm.ToString(CultureInfo.InvariantCulture),
            SecondRowEnabled = options.SecondRowEnabled,
            SecondRowIndentMm = options.SecondRowIndentMm.ToString(CultureInfo.InvariantCulture),
        };
}

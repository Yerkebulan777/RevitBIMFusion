using RespectUI.Appearance;
using System.Globalization;

namespace RespectUI.Converters.ValueConverters;

public sealed class ApplicationThemeConverter : MarkupExtension, IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        ApplicationTheme applicationTheme = (ApplicationTheme)value!;
        return applicationTheme switch
        {
            ApplicationTheme.Auto => "Auto",
            ApplicationTheme.Light => "Light",
            ApplicationTheme.Dark => "Dark",
            ApplicationTheme.HighContrast => "High contrast",
            _ => "Unknown"
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return this;
    }
}
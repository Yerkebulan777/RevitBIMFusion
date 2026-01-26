using System.Globalization;

namespace RespectUI.Converters.ValueConverters;

public sealed class WidthToUniformColumnsConverter : MarkupExtension, IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double width = (double)value!;
        int columns = (int)Math.Floor(width / 400d);
        return columns > 0 ? columns : 1;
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
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;
// Размеры строк кэшируются на один прогон; измерение не создаёт элементов Revit.
internal sealed class DimensionLabelMetrics(int _viewScale)
{
    private const double FontSampleSize = 100;
    private const double ClearanceRatio = 0.4;
    private const double WidthSafetyFactor = 1.1;
    private readonly Dictionary<ElementId, FontMetrics> _fonts = new();
    private readonly Dictionary<(ElementId TypeId, string Main, string Above, string Below), TextGlyphMetrics> _labels = new();
    internal TextGlyphMetrics Resolve(Dimension dimension, DimensionSegment? segment)
    {
        DimensionType type = dimension.DimensionType;
        string? value = segment is null ? dimension.ValueString : segment.ValueString;
        string? replacement = segment is null ? dimension.ValueOverride : segment.ValueOverride;
        string? prefix = segment is null ? dimension.Prefix : segment.Prefix;
        string? suffix = segment is null ? dimension.Suffix : segment.Suffix;
        string main = prefix + (string.IsNullOrEmpty(replacement) ? value ?? "000" : replacement) + suffix;
        string above = (segment is null ? dimension.Above : segment.Above) ?? string.Empty;
        string below = (segment is null ? dimension.Below : segment.Below) ?? string.Empty;
        var key = (type.Id, main, above, below);
        if (_labels.TryGetValue(key, out TextGlyphMetrics cached))
        {
            return cached;
        }

        if (!_fonts.TryGetValue(type.Id, out FontMetrics? font))
        {
            font = ReadFont(type);
            _fonts.Add(type.Id, font);
        }

        double width = Math.Max(MeasureWidth(main, font), MeasureWidth(above, font));
        width = Math.Max(width, MeasureWidth(below, font));
        double lineHeight = font.Height * (1 + (2 * ClearanceRatio));
        int mainLines = Math.Max(1, CountLines(main));
        int aboveLines = CountLines(above);
        int belowLines = CountLines(below);
        double height = (mainLines + aboveLines + belowLines) * lineHeight;
        // Revit оставляет TextPosition у основной строки; Below и переносы могут опускаться ниже неё.
        double bottomOffset = ((belowLines + mainLines - 1) * lineHeight) + (font.Height * ClearanceRatio);
        var metrics = new TextGlyphMetrics(width, height, bottomOffset);
        _labels.Add(key, metrics);
        return metrics;
    }

    private FontMetrics ReadFont(DimensionType type)
    {
        double height = (type.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * _viewScale;
        if (!(height > 0) || double.IsInfinity(height))
        {
            throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{type.Name}».");
        }

        string family = type.get_Parameter(BuiltInParameter.TEXT_FONT)?.AsString() ?? "Arial";
        bool bold = type.get_Parameter(BuiltInParameter.TEXT_STYLE_BOLD)?.AsInteger() == 1;
        bool italic = type.get_Parameter(BuiltInParameter.TEXT_STYLE_ITALIC)?.AsInteger() == 1;
        double widthScale = type.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)?.AsDouble() ?? 1;
        if (!(widthScale > 0) || double.IsInfinity(widthScale))
        {
            widthScale = 1;
        }

        try
        {
            var fontFamily = new FontFamily(family);
            FontStyle style = italic ? FontStyles.Italic : FontStyles.Normal;
            FontWeight weight = bold ? FontWeights.Bold : FontWeights.Normal;
            var typeface = new Typeface(fontFamily, style, weight, FontStretches.Normal);
            double capitals = typeface.CapsHeight;
            // TEXT_SIZE — высота букв, WPF измеряет em; ограничиваем знаменатель для запасного шрифта.
            double heightRatio = capitals > 0 ? Math.Min(capitals, 0.75) : 0.65;
            return new FontMetrics(typeface, height, widthScale, heightRatio);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        {
            return new FontMetrics(null, height, widthScale, 0.65);
        }
    }

    private static double MeasureWidth(string text, FontMetrics font)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        if (font.Typeface is null)
        {
            return EstimateWidth(text, font);
        }

        try
        {
            var formatted = new System.Windows.Media.FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font.Typeface, FontSampleSize, Brushes.Black, 1);
            double overhang = Math.Abs(formatted.OverhangLeading) + Math.Abs(formatted.OverhangTrailing);
            double measured = (formatted.WidthIncludingTrailingWhitespace + overhang) / FontSampleSize;
            double width = measured * font.Height * font.WidthScale * WidthSafetyFactor / font.HeightRatio;
            double clearance = font.Height * ClearanceRatio;
            return width + clearance;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        {
            return EstimateWidth(text, font);
        }
    }

    private static double EstimateWidth(string text, FontMetrics font)
    {
        int longest = 0;
        int length = 0;
        foreach (char character in text)
        {
            if (character == '\r')
            {
                continue;
            }

            if (character == '\n')
            {
                length = 0;
            }
            else
            {
                length++;
            }

            longest = Math.Max(longest, length);
        }

        // Запас на широкие символы и неизвестный шрифт, без усечения длинных замен значения.
        double width = longest * font.Height * font.WidthScale * 1.5;
        return width + (font.Height * ClearanceRatio);
    }

    private static int CountLines(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        int lines = 1;
        foreach (char character in text)
        {
            if (character == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private sealed record FontMetrics(Typeface? Typeface, double Height, double WidthScale, double HeightRatio);
}

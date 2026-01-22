namespace RespectUI.Extensions;

public static class ColorExtensions
{
    public static double GetBrightness(this Color color)
    {
        double r = color.R / 255d;
        double g = color.G / 255d;
        double b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));

        return (max + min) / 2d;
    }

    public static Color UpdateBrightness(this Color color, float brightnessDelta)
    {
        return color.Update(brightnessDelta, 0f);
    }

    public static Color Update(this Color color, float brightnessDelta, float saturationDelta)
    {
        (double h, double s, double l) = ToHsl(color);

        l = Clamp01(l + brightnessDelta / 100d);
        s = Clamp01(s + saturationDelta / 100d);

        return FromHsl(color.A, h, s, l);
    }

    public static SolidColorBrush ToBrush(this Color color, double opacity = 1d)
    {
        SolidColorBrush brush = new(color) { Opacity = Clamp01(opacity) };
        return brush;
    }

    private static (double H, double S, double L) ToHsl(Color color)
    {
        double r = color.R / 255d;
        double g = color.G / 255d;
        double b = color.B / 255d;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double h = 0d;
        double l = (max + min) / 2d;
        double d = max - min;

        double s = d == 0d ? 0d : (l > 0.5d ? d / (2d - max - min) : d / (max + min));

        if (d != 0d)
        {
            if (max == r)
            {
                h = (g - b) / d + (g < b ? 6d : 0d);
            }
            else if (max == g)
            {
                h = (b - r) / d + 2d;
            }
            else
            {
                h = (r - g) / d + 4d;
            }

            h *= 60d;
        }

        return (h, s, l);
    }

    private static Color FromHsl(byte alpha, double h, double s, double l)
    {
        double c = (1d - Math.Abs(2d * l - 1d)) * s;
        double x = c * (1d - Math.Abs((h / 60d % 2d) - 1d));
        double m = l - c / 2d;

        (double r1, double g1, double b1) = h switch
        {
            >= 0d and < 60d => (c, x, 0d),
            >= 60d and < 120d => (x, c, 0d),
            >= 120d and < 180d => (0d, c, x),
            >= 180d and < 240d => (0d, x, c),
            >= 240d and < 300d => (x, 0d, c),
            _ => (c, 0d, x)
        };

        byte r = (byte)Math.Round((r1 + m) * 255d);
        byte g = (byte)Math.Round((g1 + m) * 255d);
        byte b = (byte)Math.Round((b1 + m) * 255d);

        return Color.FromArgb(alpha, r, g, b);
    }

    private static double Clamp01(double value)
    {
        if (value < 0d) return 0d;
        if (value > 1d) return 1d;
        return value;
    }
}


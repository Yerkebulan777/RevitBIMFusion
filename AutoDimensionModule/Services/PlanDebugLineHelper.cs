using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;

    /// <summary>Золотой угол: шаг hue даёт максимальное радужное различие соседних помещений на полном круге.</summary>
    private const double GoldenAngle = 137.508;

    /// <summary>Пол-ширины запретной зоны вокруг красного 0° — он зарезервирован за периметром.</summary>
    private const double RedZoneHalf = 22.0;

    private const double GoldenFraction = 0.6180339887498949;

    private const double SaturationMin = 0.78;

    private const double SaturationRange = 0.17;

    private const double ValueMin = 0.88;

    private const double ValueRange = 0.12;

    /// <summary>
    /// Цвет помещения по индексу: hue по золотому углу на полном круге (радужное различие),
    /// отворот от красной зоны (0°±RedZoneHalf — цвет периметра), плюс лёгкая модуляция
    /// saturation/value по золотой пропорции — три оси вместо одной → цвета различимы при десятках помещений.
    /// </summary>
    public static Color GetRoomColor(int roomIndex)
    {
        double hue = AvoidRedZone((roomIndex * GoldenAngle) % 360.0);
        double saturation = SaturationMin + (SaturationRange * Fract(roomIndex * GoldenFraction));
        double value = ValueMin + (ValueRange * Fract(roomIndex * (1.0 - GoldenFraction)));

        return HsvToColor(hue, saturation, value);
    }


    /// <summary>Сдвигает hue, попавший в красную зону 0°±RedZoneHalf, к её краю — помещения не краснеют.</summary>
    private static double AvoidRedZone(double hue)
    {
        double signed = hue > 180.0 ? hue - 360.0 : hue;

        if (Math.Abs(signed) < RedZoneHalf)
        {
            return signed >= 0 ? RedZoneHalf : (360.0 - RedZoneHalf);
        }

        return ((hue % 360.0) + 360.0) % 360.0;
    }


    private static double Fract(double x) => x - Math.Floor(x);

    public static bool TryDraw(
        Document doc,
        View view,
        Line line,
        Color color,
        int weight,
        ILogger? logger,
        string? context = null)
    {
        Line viewLine = ProjectToViewPlane(line, view);

        if (viewLine.Length < 1e-9)
        {
            return false;
        }

        try
        {
            DetailCurve detailCurve = doc.Create.NewDetailCurve(view, viewLine);

            OverrideGraphicSettings overrides = new OverrideGraphicSettings()
                .SetProjectionLineColor(color)
                .SetProjectionLineWeight(weight);

            view.SetElementOverrides(detailCurve.Id, overrides);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "{Context}: DetailLine failed", context ?? "Debug line");
            return false;
        }
    }


    private static Line ProjectToViewPlane(Line line, View view)
    {
        double elevation = view.Origin.Z;
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);

        return Line.CreateBound(
            new XYZ(start.X, start.Y, elevation),
            new XYZ(end.X, end.Y, elevation));
    }


    private static Color HsvToColor(double hue, double saturation, double value)
    {
        double c = value * saturation;
        double x = c * (1 - Math.Abs((hue / 60.0) % 2 - 1));
        double m = value - c;

        double r;
        double g;
        double b;

        if (hue < 60)
        {
            r = c;
            g = x;
            b = 0;
        }
        else if (hue < 120)
        {
            r = x;
            g = c;
            b = 0;
        }
        else if (hue < 180)
        {
            r = 0;
            g = c;
            b = x;
        }
        else if (hue < 240)
        {
            r = 0;
            g = x;
            b = c;
        }
        else if (hue < 300)
        {
            r = x;
            g = 0;
            b = c;
        }
        else
        {
            r = c;
            g = 0;
            b = x;
        }

        return new Color(ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }


    private static byte ToByte(double v) => (byte)Math.Round(v * 255);
}

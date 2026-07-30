using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;

    /// <summary>Диапазон hue для помещений: 60°–300° (жёлтый → пурпурный). Красный 0° зарезервирован за периметром.</summary>
    private const double RoomHueMin = 60.0;

    private const double RoomHueRange = 240.0;

    /// <summary>Золотой угол: шаг hue даёт максимальное различие соседних помещений при любом их числе.</summary>
    private const double GoldenAngle = 137.508;

    private const double RoomSaturation = 0.85;

    private const double RoomBrightness = 0.95;

    /// <summary>Цвет помещения по индексу: HSV по золотому сечению в диапазоне без красного.</summary>
    public static Color GetRoomColor(int roomIndex)
    {
        double hue = RoomHueMin + ((roomIndex * GoldenAngle) % RoomHueRange);

        return HsvToColor(hue, RoomSaturation, RoomBrightness);
    }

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
            r = c; g = x; b = 0;
        }
        else if (hue < 120)
        {
            r = x; g = c; b = 0;
        }
        else if (hue < 180)
        {
            r = 0; g = c; b = x;
        }
        else if (hue < 240)
        {
            r = 0; g = x; b = c;
        }
        else if (hue < 300)
        {
            r = x; g = 0; b = c;
        }
        else
        {
            r = c; g = 0; b = x;
        }

        return new Color(ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }


    private static byte ToByte(double v) => (byte)Math.Round(v * 255);
}

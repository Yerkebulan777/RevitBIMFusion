using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;

    /// <summary>
    /// Цвет цепочек, слитых cross-room merge: нейтральный серый (saturation 0) — не пересекается
    /// ни с радужной палитрой GetRoomColor (saturation ≥ SaturationMin),
    /// ни с красной зоной периметра.
    /// </summary>
    public static readonly Color MergedRoomColor = new(128, 128, 128);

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
        double hue = AvoidRedZone(roomIndex * GoldenAngle % 360.0);
        double saturation = SaturationMin + (SaturationRange * Fract(roomIndex * GoldenFraction));
        double value = ValueMin + (ValueRange * Fract(roomIndex * (1.0 - GoldenFraction)));

        return HsvToColor(hue, saturation, value);
    }


    /// <summary>Сдвигает hue, попавший в красную зону 0°±RedZoneHalf, к её краю — помещения не краснеют.</summary>
    private static double AvoidRedZone(double hue)
    {
        double signed = hue > 180.0 ? hue - 360.0 : hue;

        return Math.Abs(signed) < RedZoneHalf ? signed >= 0 ? RedZoneHalf : (360.0 - RedZoneHalf) : ((hue % 360.0) + 360.0) % 360.0;
    }


    private static double Fract(double x) => x - Math.Floor(x);

    /// <summary>Имя подкатегории «Линии», которой помечается каждая отладочная линия плагина.
    /// Без метки повторный запуск не отличал свои линии от пользовательских и наслаивал дубликаты.</summary>
    private const string DebugLineStyleName = "RevitBIMFusion Debug";

    /// <summary>Стиль-метка отладочных линий (подкатегория создаётся при первом запуске).
    /// Требует открытой транзакции.</summary>
    public static ElementId EnsureDebugLineStyle(Document doc)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;

        Category debugCategory = subCategories.Contains(DebugLineStyleName)
            ? subCategories.get_Item(DebugLineStyleName)
            : doc.Settings.Categories.NewSubcategory(lines, DebugLineStyleName);

        return debugCategory.GetGraphicsStyle(GraphicsStyleType.Projection).Id;
    }


    /// <summary>Удаляет отладочные линии прежнего запуска на этом виде — только помеченные
    /// DebugLineStyleName, пользовательские detail-линии не трогает.
    /// Требует открытой транзакции.</summary>
    public static int RemovePreviousDebugLines(Document doc, View view, ILogger? logger = null)
    {
        ElementId styleId = EnsureDebugLineStyle(doc);

        ICollection<ElementId> stale =
        [
            .. new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(CurveElement))
                .Cast<CurveElement>()
                .Where(curve => curve.LineStyle?.Id == styleId)
                .Select(static curve => curve.Id),
        ];

        if (stale.Count > 0)
        {
            _ = doc.Delete(stale);
        }

        logger?.LogDebug("debug-линии: удалено с прошлого запуска {Count}", stale.Count);

        return stale.Count;
    }


    public static bool TryDraw(
        Document doc,
        View view,
        Line line,
        Color color,
        int weight,
        ILogger? logger,
        out ElementId detailLineId,
        string? context = null)
    {
        detailLineId = ElementId.InvalidElementId;
        Line viewLine = ProjectToViewPlane(line, view);

        if (viewLine.Length < 1e-9)
        {
            return false;
        }

        try
        {
            DetailCurve detailCurve = doc.Create.NewDetailCurve(view, viewLine);

            // Метка «своя линия» — по ней следующий запуск удалит эту линию (RemovePreviousDebugLines).
            // Стиль ищется на каждой линии, а не протаскивается параметром через оба сервиса:
            // это поиск подкатегории по имени, сотня вызовов за прогон ничего не стоит.
            detailCurve.LineStyle = doc.GetElement(EnsureDebugLineStyle(doc));

            OverrideGraphicSettings overrides = new OverrideGraphicSettings()
                .SetProjectionLineColor(color)
                .SetProjectionLineWeight(weight);

            view.SetElementOverrides(detailCurve.Id, overrides);
            detailLineId = detailCurve.Id;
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
        double x = c * (1 - Math.Abs((hue / 60.0 % 2) - 1));
        double m = value - c;

        (double r, double g, double b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new Color(ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }


    private static byte ToByte(double v) => (byte)Math.Round(v * 255);
}

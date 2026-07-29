using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;

    private static readonly double _debugBoundaryOffset =
        UnitManager.MmToFoot(PlanDimensionThresholds.DebugBoundaryOffsetMm);

    /// <summary>Палитра отладочных цветов: по одному на помещение (индекс — детерминированный порядок комнат).</summary>
    private static readonly Color[] _roomPalette =
    [
        new(255, 0, 0),     // красный
        new(0, 176, 80),    // зелёный
        new(0, 112, 192),   // синий
        new(255, 192, 0),   // оранжевый
        new(112, 48, 160),  // фиолетовый
        new(0, 176, 240),   // голубой
        new(197, 90, 17),   // коричневый
        new(0, 0, 0),       // чёрный
    ];

    /// <summary>Цвет помещения по детерминированному индексу (стабилен между запусками).</summary>
    public static Color GetRoomColor(int roomIndex) =>
        _roomPalette[((roomIndex % _roomPalette.Length) + _roomPalette.Length) % _roomPalette.Length];

    public static int DrawLines(
        Document doc,
        View view,
        IEnumerable<Line> lines,
        Color color,
        ILogger? logger,
        string? context = null,
        int weight = DefaultWeight)
    {
        int drawn = 0;

        foreach (Line line in lines)
        {
            if (TryDraw(doc, view, line, color, weight, logger, context))
            {
                drawn++;
            }
        }

        return drawn;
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


    public static Line? TryOffsetSegmentInward(RoomBoundarySegment boundary, ILogger? logger = null)
    {
        Line segment = boundary.Segment;
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return null;
        }

        XYZ mid = segment.Evaluate(0.5, true);

        // Внутрь определяем топологически (IsPointInRoom), а не по центроиду — см. RoomOffsetLineBuilder.
        XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
            segment,
            boundary.Room,
            boundary.RoomCentroid,
            logger,
            PlanDimensionThresholds.RoomInteriorStepMm,
            PlanDimensionThresholds.RoomSideProbeMm);

        XYZ offset = inwardNormal * _debugBoundaryOffset;

        return Line.CreateBound(start + offset, end + offset);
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
}

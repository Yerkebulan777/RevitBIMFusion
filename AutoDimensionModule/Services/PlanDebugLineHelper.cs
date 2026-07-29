using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;
    public const double DebugBoundaryOffsetMm = 500.0;

    public static readonly Color BoundaryLineColor = new(255, 0, 0);

    /// <summary>Цвет объединённых коллинеарных границ (созданных по самой удалённой от стены линии).</summary>
    public static readonly Color MergedLineColor = new(0, 176, 0);

    private static readonly double _debugBoundaryOffset = UnitManager.MmToFoot(DebugBoundaryOffsetMm);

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


    public static Line? TryOffsetSegmentInward(RoomBoundarySegment boundary)
    {
        Line segment = boundary.Segment;
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.GetLength() < 1e-9)
        {
            return null;
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = segment.Evaluate(0.5, true);

        var inwardNormal = new XYZ(-direction.Y, direction.X, 0);
        if ((boundary.RoomCentroid - mid).DotProduct(inwardNormal) < 0)
        {
            inwardNormal = inwardNormal.Negate();
        }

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

using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterDimensionService
{
    private const int PerimeterWeight = 10;

    public static int DrawDebugLines(View view, PerimeterFindResult perimeter, ElementId lineStyleId)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view);

        PerimeterContourOffset.Result offset = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid);
        int drawnValid = DrawLines(view, offset.Lines, DebugWorksets.PerimeterColor, "perimeter contour", lineStyleId);
        int drawnHang = DrawLines(view, result.HangLines, DebugWorksets.PerimeterHangColor, "perimeter contour: hanging", lineStyleId);

        return drawnValid + drawnHang;
    }

    // Тот же паттерн, что RoomDimensionService.DrawDebugLines: PlanDebugLineHelper.TryDraw сам
    // обрабатывает отказы API, отдельная SubTransaction на линию не нужна.
    private static int DrawLines(
        View view, IReadOnlyList<Line> lines, Color color, string context, ElementId lineStyleId)
    {
        int drawn = 0;

        foreach (Line line in lines)
        {
            if (PlanDebugLineHelper.TryDraw(
                    view.Document,
                    view,
                    line,
                    color,
                    PerimeterWeight,
                    null,
                    out _,
                    context,
                    lineStyleId: lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }
}

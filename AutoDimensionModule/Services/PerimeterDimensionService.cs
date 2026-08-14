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
        int drawnValid = DrawLines(view, offset.Lines, DebugWorksets.PerimeterColor, "контур", lineStyleId);
        int drawnHang = DrawLines(view, result.HangLines, DebugWorksets.PerimeterHangColor, "контур: висящие", lineStyleId);

        return drawnValid + drawnHang;
    }

    private static int DrawLines(
        View view, IReadOnlyList<Line> lines, Color color, string context, ElementId lineStyleId)
    {
        int drawn = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            if (TryDrawLine(view, lines[index], color, context, index, lineStyleId))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static bool TryDrawLine(
        View view, Line line, Color color, string context, int index, ElementId lineStyleId)
    {
        using var subTransaction = new SubTransaction(view.Document);
        TransactionStatus startStatus = subTransaction.Start();

        if (startStatus != TransactionStatus.Started)
        {
            return false;
        }

        if (!PlanDebugLineHelper.TryDraw(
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
            RollBackOrThrow(subTransaction);
            return false;
        }

        TransactionStatus commitStatus = subTransaction.Commit();

        if (commitStatus == TransactionStatus.Committed)
        {
            return true;
        }

        if (subTransaction.GetStatus() == TransactionStatus.Started)
        {
            RollBackOrThrow(subTransaction);
        }
        else if (subTransaction.GetStatus() != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"SubTransaction стороны {index} завершилась со статусом {subTransaction.GetStatus()}");
        }

        return false;
    }

    private static void RollBackOrThrow(SubTransaction subTransaction)
    {
        TransactionStatus rollbackStatus = subTransaction.RollBack();

        if (rollbackStatus != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"Не удалось отменить SubTransaction контура, статус {rollbackStatus}");
        }
    }
}

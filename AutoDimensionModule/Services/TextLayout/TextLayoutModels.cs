using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegment(double Length, XYZ Center);

internal readonly record struct TextLayoutLine(XYZ Along, XYZ Perpendicular, IReadOnlyList<TextLayoutSegment> Segments);

internal enum TextLayoutOutcome
{
    Missed = 0, // Не удалось разместить текст
    LeaveDefault = 1, // Оставить текст в его исходной позиции
    Placed = 2, // Текст успешно размещен с лидером
}

/// <summary>
/// Представляет решение о макете текста для сегмента измерения.
/// </summary>
internal readonly record struct TextLayoutDecision(int SegmentIndex, TextLayoutOutcome Outcome, XYZ Position, TextOutline Outline, bool RequiresLeader);

/// <summary>
/// Входные данные для процесса макета текста.
/// </summary>
internal sealed record TextLayoutInput(TextLayoutLine Line, TextGlyphMetrics GlyphMetrics, IReadOnlyList<Outline> Obstacles, IReadOnlyList<PlanarSegment> LeaderObstacles, double CutElevation);

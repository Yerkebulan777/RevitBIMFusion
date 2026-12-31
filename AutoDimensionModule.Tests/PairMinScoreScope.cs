using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Tests;

internal sealed class PairMinScoreScope : IDisposable
{
    private readonly double _saved = DimensionThresholds.MergePairMinScore;

    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;

    private readonly double _savedMergeMaxPerp = DimensionThresholds.MergeMaxPerpMm;

    private readonly double _savedWallAhead = DimensionThresholds.RoomOffsetBaseRightOrBelowMm;

    private readonly double _savedWallBehind = DimensionThresholds.RoomOffsetBaseLeftOrAboveMm;

    private readonly double _savedCommonEndTouch = DimensionThresholds.CommonEndTouchMm;

    // Тесты механики склейки проверяют геометрию и стены при мягких минимумах, а не сами пороги: линия — -5, пара — 0.
    // Стены и колонны: симметричные 300 мм, если тест не задаёт ahead/behind (боевые 500/250 проверяют отдельные тесты).
    // Касание торцов выключено (-1: совпадение концов не в счёт), иначе бонус Common меняет итоги существующих пар.
    internal PairMinScoreScope(double lineMin = -5, double pairMin = 0, double? maxPerp = null, double wallAhead = 300, double wallBehind = 300)
    {
        DimensionThresholds.RoomOffsetBaseRightOrBelowMm = wallAhead;
        DimensionThresholds.RoomOffsetBaseLeftOrAboveMm = wallBehind;
        if (maxPerp is double limit)
        {
            DimensionThresholds.MergeMaxPerpMm = limit;
        }
        DimensionThresholds.MergeLineMinScore = lineMin;
        DimensionThresholds.MergePairMinScore = pairMin;
        DimensionThresholds.CommonEndTouchMm = -1;
    }

    // Минимумы склейки до 2026-10-26, приведённые к шкале [-1, +1] (линия 0.3, пара 0.4): на них написаны тесты границ порогов.
    internal static PairMinScoreScope Legacy()
        => new(lineMin: 0.3, pairMin: 0.4);

    public void Dispose()
    {
        DimensionThresholds.MergeMaxPerpMm = _savedMergeMaxPerp;
        DimensionThresholds.RoomOffsetBaseRightOrBelowMm = _savedWallAhead;
        DimensionThresholds.RoomOffsetBaseLeftOrAboveMm = _savedWallBehind;
        DimensionThresholds.MergePairMinScore = _saved;
        DimensionThresholds.MergeLineMinScore = _savedLine;
        DimensionThresholds.CommonEndTouchMm = _savedCommonEndTouch;
    }
}

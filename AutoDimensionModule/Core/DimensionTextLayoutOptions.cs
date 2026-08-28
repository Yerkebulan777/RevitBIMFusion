using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Порядок членов = дефолт XmlSerializer для отсутствующего элемента секции (первый член = 0).
// Публичные: значения сериализуются в публичную XML-секцию PlanDimensionSettings.TextLayout.

public enum DimensionTextLayoutEngine
{
    Exact,
    FirstFit,
}

public enum FitObstaclePolicy
{
    Leader,
    Reset,
}

public enum RowAlongRule
{
    EdgeRanks,
    SegmentCenter,
    RunCenter,
}

public enum AlongShiftModuleMode
{
    Formula,
    Fixed,
}

public enum LeaderSide
{
    Auto,
    Outward,
    Inward,
}

/// <summary>
/// Конфигурация точного конвейера раскладки размерного текста (§7 AutoDimension-TextLayout.md).
/// Все размеры — футы; веса и множители (ряды, слоты, зазоры колонки) — безразмерные.
/// </summary>
internal sealed record DimensionTextLayoutOptions(
    DimensionTextLayoutEngine Engine,
    double EpsilonFt,
    IReadOnlyList<int> FitSlots,
    FitObstaclePolicy FitObstaclePolicy,
    IReadOnlyList<int> PerpLevels,
    bool TerminalAllowPerp,
    RowAlongRule RowAlongRule,
    AlongShiftModuleMode AlongShiftModuleMode,
    double AlongShiftModuleFixedFt,
    LeaderSide LeaderSide,
    double LeaderColumnGap,
    double CellGap,
    int LeaderMaxCells,
    int MaxRunSize,
    double PerpWeight,
    double AlongWeight,
    double LeaderWeight)
{
    internal static DimensionTextLayoutOptions Default { get; } = new(
        Engine: DimensionTextLayoutEngine.Exact,
        EpsilonFt: UnitManager.MmToFoot(1),
        FitSlots: [0],
        FitObstaclePolicy: FitObstaclePolicy.Leader,
        PerpLevels: [2, -2, 4, -4, 6],
        TerminalAllowPerp: false,
        RowAlongRule: RowAlongRule.EdgeRanks,
        AlongShiftModuleMode: AlongShiftModuleMode.Formula,
        AlongShiftModuleFixedFt: UnitManager.MmToFoot(600),
        LeaderSide: LeaderSide.Auto,
        LeaderColumnGap: 1.0,
        CellGap: 0.5,
        LeaderMaxCells: 6,
        MaxRunSize: 40,
        PerpWeight: 1,
        AlongWeight: 1,
        LeaderWeight: 2);

    // Секция XML хранит мм (§7), граница движка — футы. Нарушение инвариантов I1–I3 —
    // LogError и значения по умолчанию (ошибка в лог, без падения команды).
    internal static DimensionTextLayoutOptions Create(PlanDimensionSettings.TextLayoutSettings? settings, ILogger? logger)
    {
        if (settings is null)
        {
            return Default;
        }

        string? violation = FindViolation(settings);
        if (violation is not null)
        {
            logger?.LogError(
                "dimensions text layout config: {Violation}, defaults applied",
                violation);
            return Default;
        }

        return new DimensionTextLayoutOptions(
            settings.Engine,
            UnitManager.MmToFoot(settings.Epsilon),
            settings.FitSlots ?? [],
            settings.FitObstaclePolicy,
            settings.PerpLevels ?? [],
            settings.TerminalAllowPerp,
            settings.RowAlongRule,
            settings.AlongShiftModuleMode,
            UnitManager.MmToFoot(settings.AlongShiftModuleFixed),
            settings.LeaderSide,
            settings.LeaderColumnGap,
            settings.CellGap,
            settings.LeaderMaxCells,
            settings.MaxRunSize,
            settings.PerpWeight,
            settings.AlongWeight,
            settings.LeaderWeight);
    }

    private static string? FindViolation(PlanDimensionSettings.TextLayoutSettings settings)
    {
        // I1: полосы рядов попарно не пересекаются и не пересекают inline-полосу [−h/2, +h/2]:
        // для любых двух уровней k, k' (включая 0): |k − k'| ≥ 2 — полосы разделены зазором,
        // касание перестаёт быть коллизией («первый ряд — не ближе 2·h», §7).
        IReadOnlyList<int> levels = settings.PerpLevels ?? [];
        if (levels.Count > 0)
        {
            var seen = new HashSet<int> { 0 };
            foreach (int level in levels)
            {
                foreach (int other in seen)
                {
                    if (Math.Abs(level - other) < 2)
                    {
                        return "rows must be pairwise separated from the inline band by at least two heights (I1)";
                    }
                }

                _ = seen.Add(level);
            }
        }
        else
        {
            return "rows list must not be empty (I1)";
        }

        if (settings.LeaderColumnGap <= 0)
        {
            return "LeaderColumnGap must be positive (I2)";
        }

        if (settings.CellGap < 0)
        {
            return "CellGap must be non-negative (I2)";
        }

        if (settings.MaxRunSize < 1)
        {
            return "MaxRunSize must be at least 1 (I3)";
        }

        if (settings.LeaderMaxCells < 1)
        {
            return "LeaderMaxCells must be at least 1 (I3)";
        }

        if (settings.PerpWeight < 0 || settings.AlongWeight < 0 || settings.LeaderWeight < 0)
        {
            return "weights must be non-negative (I3)";
        }

        if (settings.AlongShiftModuleMode == AlongShiftModuleMode.Fixed && settings.AlongShiftModuleFixed <= 0)
        {
            return "AlongShiftModuleFixed must be positive when the module mode is Fixed";
        }

        return null;
    }
}
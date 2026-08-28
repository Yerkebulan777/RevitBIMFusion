using AutoDimensionModule.Core;

namespace AutoDimensionModule.Models;

/// <summary>Настройки команды, сохраняемые между запусками в XML-файле.</summary>
public sealed class PlanDimensionSettings
{
    public string HorizontalDimensionTypeName { get; set; } = string.Empty;

    public string VerticalDimensionTypeName { get; set; } = string.Empty;

    /// <summary>Секция раскладки размерного текста (AutoDimension-TextLayout.md); размеры — мм.</summary>
    public TextLayoutSettings TextLayout { get; set; } = new();

    /// <summary>XML-секция раскладки текста. Дефолты — Docs/AutoDimension-TextLayout.md;
    /// отсутствующая секция в старом файле даёт те же дефолты.</summary>
    public sealed class TextLayoutSettings
    {
        public DimensionTextLayoutEngine Engine { get; set; } = DimensionTextLayoutEngine.Exact;

        public int Epsilon { get; set; } = 1;

        public List<int> FitSlots { get; set; } = [0];

        public FitObstaclePolicy FitObstaclePolicy { get; set; } = FitObstaclePolicy.Leader;

        public List<int> PerpLevels { get; set; } = [2, -2, 4, -4, 6];

        public bool TerminalAllowPerp { get; set; }

        public RowAlongRule RowAlongRule { get; set; } = RowAlongRule.EdgeRanks;

        public AlongShiftModuleMode AlongShiftModuleMode { get; set; } = AlongShiftModuleMode.Formula;

        public int AlongShiftModuleFixed { get; set; } = 600;

        public LeaderSide LeaderSide { get; set; } = LeaderSide.Auto;

        public double LeaderColumnGap { get; set; } = 1.0;

        public double CellGap { get; set; } = 0.5;

        public int LeaderMaxCells { get; set; } = 6;

        public int MaxRunSize { get; set; } = 40;

        public double PerpWeight { get; set; } = 1;

        public double AlongWeight { get; set; } = 1;

        public double LeaderWeight { get; set; } = 2;
    }
}
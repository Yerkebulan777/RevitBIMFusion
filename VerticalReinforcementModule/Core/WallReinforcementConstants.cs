using RevitUtils.Helpers;

namespace VerticalReinforcementModule.Core;

/// <summary>Все константы раскладки армирования стены в мм; футы — через <see cref="Ft"/>.</summary>
public static class WallReinforcementConstants
{
    // ── Защитные слои (RebarHostData, этап 1.3) ──────────────────
    public const double SideCoverMm = 25;
    public const double BottomCoverMm = 50;
    public const double TopCoverMm = 50;

    // ── Вертикальные стержни В1 (этап 2) ────────────────────────
    public const double VerticalBarSpacingMm = 200;
    public const double TopClearanceMm = 50;
    public const double SlabLaunchMm = 200;
    public const double VerticalDiameterMm = 10;
    public const string VerticalMark = "A500C";
    // TODO(конструктор): уточнить длину анкеровки L_anc по СП 63.13330 — плейсхолдер.
    public const double AnchorageLengthMm = 300;

    // ── Горизонтальные стержни Поз.1 (этап 3) ────────────────────
    public const double HorizontalFirstRowOffsetMm = 50;
    public const double HorizontalSpacingMm = 200;
    public const int HorizontalRowCount = 6;
    public const double BarMaxLengthMm = 11700;
    // TODO(конструктор): уточнить величину нахлёста по СП 63.13330 — плейсхолдер.
    public const double LapSpliceMm = 400;

    // ── Шпильки Ш1 (этап 4) ──────────────────────────────────────
    public const double StudGridMm = 400;
    public const double StudDiameterMm = 6;
    public const string StudMark = "A240";

    /// <summary>Перевод миллиметров в футы (модельные единицы Revit).</summary>
    public static double Ft(double mm) => UnitManager.MmToFoot(mm);
}
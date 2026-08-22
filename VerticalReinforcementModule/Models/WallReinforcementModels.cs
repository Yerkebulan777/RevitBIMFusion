using Autodesk.Revit.DB;

namespace VerticalReinforcementModule.Models;

/// <summary>Геометрия стены, прочитанная на этапе 1: ось, габариты, отметки, плита под стеной.</summary>
public sealed class WallGeometryInput
{
    /// <summary>Стена-хозяин.</summary>
    public Wall Wall { get; init; } = null!;

    /// <summary>Прямая ось стены (дуговые стены не поддерживаются).</summary>
    public Line Axis { get; init; } = null!;

    /// <summary>Длина стены по оси, мм.</summary>
    public double LengthMm { get; init; }

    /// <summary>Высота стены, мм.</summary>
    public double HeightMm { get; init; }

    /// <summary>Толщина стены из типа, мм.</summary>
    public double WidthMm { get; init; }

    /// <summary>Отметка низа стены, футы.</summary>
    public double BaseZ { get; init; }

    /// <summary>Отметка верха стены, футы.</summary>
    public double TopZ { get; init; }

    /// <summary>Плита под стеной (ближайшая сверху-вниз); null — плиты нет.</summary>
    public Element? Slab { get; init; }

    /// <summary>true — плита под стеной найдена (запуск стержней в плиту возможен).</summary>
    public bool HasSlab { get; init; }
}

/// <summary>План одного вертикального ряда стержней В1 (этап 2).</summary>
public sealed class VerticalBarPlan
{
    /// <summary>Верх стержня (высота стены − верхний защитный слой), футы.</summary>
    public double ZTop { get; init; }

    /// <summary>Низ стержня (запуск в плиту), футы.</summary>
    public double ZBottom { get; init; }

    /// <summary>Длина анкеровки Г-отгона, мм (TODO: уточнить по СП 63.13330).</summary>
    public double AnchorageMm { get; init; }

    /// <summary>Точка сгиба Г-отгона, футы.</summary>
    public XYZ BendPoint { get; init; } = null!;

    /// <summary>Индекс ряда (0 — внешний, 1 — внутренний).</summary>
    public int RowIndex { get; init; }

    /// <summary>Смещение ряда от оси стены по нормали, футы (знак — сторона).</summary>
    public double Offset { get; init; }

    /// <summary>Осевые точки стержней ряда (используются X/Y; Z — опорная отметка).</summary>
    public List<XYZ> AxisPoints { get; init; } = [];
}

/// <summary>План одного горизонтального прогона Поз.1 (этап 3).</summary>
public sealed class HorizontalBarPlan
{
    /// <summary>Отметка ряда, футы.</summary>
    public double Z { get; init; }

    /// <summary>Слой (0 — внешний защитный, 1 — внутренний).</summary>
    public int Layer { get; init; }

    /// <summary>Смещение от оси стены по нормали, футы.</summary>
    public double Offset { get; init; }

    /// <summary>Сегменты погонажа; при длине стены &gt; 11.7 м — с нахлёстами.</summary>
    public List<Line> Segments { get; init; } = [];
}

/// <summary>Форма шпильки Ш1.</summary>
public enum StudShape
{
    /// <summary>С-образная.</summary>
    LetterC,

    /// <summary>П-образная.</summary>
    LetterP,
}

/// <summary>План одной шпильки Ш1 (этап 4).</summary>
public sealed class StudPlan
{
    /// <summary>Точка узла пересечения рядов (X/Y — ось стержня, Z — отметка горизонтального ряда).</summary>
    public XYZ Point { get; init; } = null!;

    /// <summary>true — охват с внешнего защитного слоя, false — с внутреннего.</summary>
    public bool OuterRow { get; init; }

    /// <summary>Форма шпильки (TODO: уточнить С или П и крюки).</summary>
    public StudShape Shape { get; init; }

    /// <summary>Плечи шпильки (охват обоих рядов), мм.</summary>
    public double ArmsMm { get; init; }
}

/// <summary>Полный план армирования одной стены: этапы 1–4, вход для создания Rebar (этап 5).</summary>
public sealed class WallReinforcementPlan(WallGeometryInput geometry)
{
    /// <summary>Геометрия стены (этап 1).</summary>
    public WallGeometryInput Geometry { get; } = geometry;

    /// <summary>Вертикальные ряды В1 (этап 2).</summary>
    public List<VerticalBarPlan> VerticalBars { get; } = [];

    /// <summary>Горизонтальные прогоны Поз.1 (этап 3).</summary>
    public List<HorizontalBarPlan> HorizontalBars { get; } = [];

    /// <summary>Шпильки Ш1 (этап 4).</summary>
    public List<StudPlan> Studs { get; } = [];
}
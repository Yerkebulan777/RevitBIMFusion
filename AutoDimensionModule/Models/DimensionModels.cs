using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace AutoDimensionModule.Models;

/// <summary>Вес (приоритет) элемента границы: чем меньше значение, тем валиднее грань и тем короче она
/// имеет право быть. Числа значимы — по ним идёт сравнение (вес группы = минимум) и таблица порогов
/// отсева (DimensionThresholds.MinLengthMmForWeight).</summary>
public enum BoundaryWeight
{
    /// <summary>«Утеплители».</summary>
    Insulation = 0,

    /// <summary>«Стены наружные» / «Стены внутренние» / «Перегородки».</summary>
    Wall = 1,

    /// <summary>«Отделка» / «Фасады».</summary>
    Finish = 2,

    /// <summary>«Витражи» / «Временные конструкции».</summary>
    Auxiliary = 3,

    /// <summary>«Колонны монолитные» — по типовому параметру «Группа модели».</summary>
    Column = 4,

    /// <summary>Невидимое на активном виде и всё без «Группы модели» — линии разделения помещений
    /// сюда же, по сути это то же самое (носителя размера за гранью нет).</summary>
    Invisible = 5,
}

/// <summary>Сырая finish-грань: один элемент, одна комната (тесселляция, до offset/merge); вес — приоритет элемента, считается один раз при сборе.</summary>
public sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    BoundaryWeight Weight,
    Line Segment);

public sealed record BoundarySegmentRef(Room Room, ElementId BoundaryElementId, Line Segment);

/// <summary>Смещённая finish-грань после offset/merge: вес — минимальный (самый приоритетный) вес граней линии, доминанта — самый длинный исходный сегмент (источник Room/ElementId для отсева).</summary>
public sealed record RoomLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double OffsetMm,
    double AlongMin,
    double AlongMax,
    BoundaryWeight Weight,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms,
    BoundarySegmentRef Dominant);

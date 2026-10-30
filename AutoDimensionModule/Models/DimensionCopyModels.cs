using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

/// <summary>Итог переноса одной цепочки или вида. Код статуса — <see cref="DimensionCopyStatusCode"/>.</summary>
internal enum DimensionCopyStatus
{
    Ready,
    Created,
    AlreadyPresent,
    ExistingEquivalent,
    NearbyExisting,
    OutdatedCopy,
    HostNotFound,
    AmbiguousHost,
    FaceNotFound,
    SegmentMismatch,
    SourceInconsistent,
    Unsupported,
    Rejected,
    Failed,
}

internal static class DimensionCopyStatusCode
{
    internal static string ToCode(this DimensionCopyStatus status) => status switch
    {
        DimensionCopyStatus.Ready => "ready",
        DimensionCopyStatus.Created => "created",
        DimensionCopyStatus.AlreadyPresent => "already-present",
        DimensionCopyStatus.ExistingEquivalent => "existing-equivalent",
        DimensionCopyStatus.NearbyExisting => "nearby-existing",
        DimensionCopyStatus.OutdatedCopy => "outdated-copy",
        DimensionCopyStatus.HostNotFound => "host-not-found",
        DimensionCopyStatus.AmbiguousHost => "ambiguous-host",
        DimensionCopyStatus.FaceNotFound => "face-not-found",
        DimensionCopyStatus.SegmentMismatch => "segment-mismatch",
        DimensionCopyStatus.SourceInconsistent => "source-inconsistent",
        DimensionCopyStatus.Unsupported => "unsupported",
        DimensionCopyStatus.Rejected => "rejected",
        DimensionCopyStatus.Failed => "failed",
        _ => "unknown",
    };

    /// <summary>Причина для окна результата: коротко и по-русски, детали остаются в логе.</summary>
    internal static string ToText(this DimensionCopyStatus status) => status switch
    {
        DimensionCopyStatus.HostNotFound => "на целевом виде нет стены/оси на этом месте",
        DimensionCopyStatus.AmbiguousHost => "несколько подходящих стен/осей",
        DimensionCopyStatus.FaceNotFound => "грань стены сдвинута больше допуска или не перекрывается",
        DimensionCopyStatus.SegmentMismatch => "длины сегментов не совпали",
        DimensionCopyStatus.SourceInconsistent => "исходный размер не читается или не сходится",
        DimensionCopyStatus.Unsupported => "тип размера не поддерживается",
        DimensionCopyStatus.NearbyExisting => "уже существует",
        DimensionCopyStatus.OutdatedCopy => "копия устарела",
        DimensionCopyStatus.Rejected => "Revit отклонил создание",
        DimensionCopyStatus.Failed => "сбой",
        _ => status.ToCode(),
    };

    internal static bool IsSuccess(this DimensionCopyStatus status) =>
        status is DimensionCopyStatus.Ready or DimensionCopyStatus.Created
            or DimensionCopyStatus.AlreadyPresent or DimensionCopyStatus.ExistingEquivalent;

    internal static bool IsSkip(this DimensionCopyStatus status) =>
        status is DimensionCopyStatus.HostNotFound or DimensionCopyStatus.AmbiguousHost
            or DimensionCopyStatus.FaceNotFound or DimensionCopyStatus.SegmentMismatch or DimensionCopyStatus.SourceInconsistent
            or DimensionCopyStatus.Unsupported or DimensionCopyStatus.NearbyExisting;
}

/// <summary>XY размерной линии на Cut Plane: начало, единичное направление и длина. Z не участвует в сравнении.</summary>
internal readonly record struct CopyLinePlan(XYZ Start, XYZ Direction, double Length)
{
    internal XYZ End => Start + (Direction * Length);

    internal XYZ Normal => new(-Direction.Y, Direction.X, 0);

    internal static CopyLinePlan? TryCreate(XYZ start, XYZ end, double minimumLength)
    {
        XYZ delta = end - start;
        double length = Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y));
        return length < minimumLength
            ? null
            : new CopyLinePlan(new XYZ(start.X, start.Y, 0), new XYZ(delta.X / length, delta.Y / length, 0), length);
    }

    internal double Along(XYZ point) => (point - Start).DotProduct(Direction);

    internal double Offset(XYZ point) => (point - Start).DotProduct(Normal);

    internal XYZ PointAt(double along) => Start + (Direction * along);

    internal CopyLinePlan Reversed() => new(End, new XYZ(-Direction.X, -Direction.Y, 0), Length);
}

/// <summary>Прямая ось стены или Grid в плане; толщина — только у стены.</summary>
internal readonly record struct CopyHostAxis(
    long HostId,
    bool IsGrid,
    XYZ Start,
    XYZ End,
    XYZ Direction,
    double Length,
    double Thickness)
{
    internal static CopyHostAxis? TryCreate(long hostId, bool isGrid, XYZ start, XYZ end, double thickness, double minimumLength)
        => CopyLinePlan.TryCreate(start, end, minimumLength) is { } line
            ? new CopyHostAxis(hostId, isGrid, line.Start, line.End, line.Direction, line.Length, thickness)
            : null;
}

/// <summary>
/// Одна привязка: знаковая координата вдоль линии, смещение центра грани по нормали линии и
/// полуширина грани поперёк линии (у оси — 0). По полуширине грань цели ищется «на том же месте».
/// </summary>
internal readonly record struct CopyWitness(long HostId, bool IsGrid, double Along, double Offset, double HalfSpan = 0);

/// <summary>Грань стены цели в координатах линии размера: плоскость (Along) и интервал поперёк линии.</summary>
internal readonly record struct CopyFacePlan(long HostId, double Along, double OffsetMin, double OffsetMax);

/// <summary>
/// Текст одного сегмента источника. Смещения текста и выноски — от Origin сегмента в XY:
/// у копии та же XY-линия, поэтому смещение переносится без пересчёта. Null — значение не читалось.
/// </summary>
internal sealed record CopySegmentText(
    XYZ Origin,
    XYZ? TextOffset,
    XYZ? LeaderOffset,
    string Prefix,
    string Suffix,
    string Above,
    string Below,
    string ValueOverride);

/// <summary>Раскладка текста источника: сегменты в порядке Revit и выноска единичного размера.</summary>
internal sealed record CopyTextLayout(IReadOnlyList<CopySegmentText> Segments, bool? HasLeader);

/// <summary>Геометрический снимок размера источника. Никаких живых Revit-объектов.</summary>
internal sealed record CopyChainSource(
    long DimensionId,
    string UniqueId,
    long DimensionTypeId,
    CopyLinePlan? Line,
    IReadOnlyList<CopyWitness> Witnesses,
    IReadOnlyList<CopyHostAxis> Hosts,
    IReadOnlyList<double> Segments,
    DimensionCopyStatus Status,
    string Detail,
    CopyTextLayout? Text = null);

/// <summary>Линия существующего размера цели и границы его привязок вдоль неё: для проверки «рядом уже есть».</summary>
internal readonly record struct CopyExistingSpan(CopyLinePlan Line, double AlongMin, double AlongMax);

/// <summary>Геометрическая подпись цепочки: упорядоченные хосты и координаты witness + длина линии.</summary>
internal sealed record CopyChainSignature(IReadOnlyList<long> HostIds, IReadOnlyList<double> Alongs, double Length);

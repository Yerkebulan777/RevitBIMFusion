using Autodesk.Revit.DB;
using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegment(double Length, XYZ Center, VisibleText Text);

internal readonly record struct LabelPoint(double X, double Y)
{
    internal double Length => Math.Sqrt((X * X) + (Y * Y));

    internal double Dot(LabelPoint other) => (X * other.X) + (Y * other.Y);

    // Поворот на +90°.
    internal LabelPoint Perp => new(-Y, X);
    public static LabelPoint operator +(LabelPoint left, LabelPoint right) => new(left.X + right.X, left.Y + right.Y);
    public static LabelPoint operator -(LabelPoint left, LabelPoint right) => new(left.X - right.X, left.Y - right.Y);
    public static LabelPoint operator *(LabelPoint point, double scale) => new(point.X * scale, point.Y * scale);
}

// Axis — ось ширины, Up — верх глифа. AABB только для индекса; занятость — SAT.
internal readonly record struct LabelQuad(LabelPoint Center, LabelPoint Axis, double HalfWidth, double HalfHeight)
{
    internal LabelPoint Up => Axis.Perp;

    internal XyBox Bounds
    {
        get
        {
            double extentX = (Math.Abs(Axis.X) * HalfWidth) + (Math.Abs(Axis.Y) * HalfHeight);
            double extentY = (Math.Abs(Axis.Y) * HalfWidth) + (Math.Abs(Axis.X) * HalfHeight);
            return new XyBox(Center.X - extentX, Center.Y - extentY, Center.X + extentX, Center.Y + extentY);
        }
    }

    internal static LabelQuad FromBox(XyBox box) =>
        new(new LabelPoint((box.MinX + box.MaxX) / 2, (box.MinY + box.MaxY) / 2), new LabelPoint(1, 0), (box.MaxX - box.MinX) / 2, (box.MaxY - box.MinY) / 2);

    // Касание до допуска — свободно.
    internal bool Intersects(LabelQuad other) =>
        Overlaps(other, Axis) && Overlaps(other, Up) && Overlaps(other, other.Axis) && Overlaps(other, other.Up);

    // Отрезок a–b режет рамку дольше minLength. В осях рамки она — прямоугольник, поэтому работает XyBox.Crossed.
    internal bool CrossedBy(LabelPoint a, LabelPoint b, double minLength)
    {
        LabelPoint local1 = Local(a);
        LabelPoint local2 = Local(b);
        return new XyBox(-HalfWidth, -HalfHeight, HalfWidth, HalfHeight).Crossed(local1.X, local1.Y, local2.X, local2.Y, minLength);
    }

    // X — вдоль Axis, Y — вдоль Up (Axis единичный).
    private LabelPoint Local(LabelPoint point) => new((point - Center).Dot(Axis), (point - Center).Dot(Up));

    private bool Overlaps(LabelQuad other, LabelPoint axis) =>
        Math.Abs((other.Center - Center).Dot(axis)) + LabelLayoutConfig.GeometryTolerance < Radius(axis) + other.Radius(axis);

    private double Radius(LabelPoint axis) => (HalfWidth * Math.Abs(Axis.Dot(axis))) + (HalfHeight * Math.Abs(Up.Dot(axis)));
}

// Fit — на линии в пределах сегмента. LineShort — сперва на линии. RowShort — сразу ряды.
internal enum LabelKind
{
    Fit,
    LineShort,
    RowShort,
}

[Flags]
internal enum AlongDirection
{
    None = 0,
    Negative = 1,
    Positive = 2,
    Both = Negative | Positive,
}

internal readonly record struct LabelRole(LabelKind Kind, AlongDirection Directions, AlongDirection Preferred = AlongDirection.None, int StackGroupId = 0)
{
    internal AlongDirection LineDirections { get; init; } = Directions;

    internal AlongDirection AlongPreference => Preferred == AlongDirection.None ? Directions : Preferred;

    // Край цепочки вне помещения и его колонка (тоже вне помещения): место вне помещения не хуже, чем внутри.
    internal bool IgnoresRoom { get; init; }
}

internal sealed record LayoutLabel(int Id, int ChainId, int Sequence, double Length, LabelPoint Origin, LabelPoint DefaultPosition, LabelPoint Along, LabelPoint Normal, double Width, double Height, double BottomOffset = 0, string ChainKey = "", int CharCount = 0)
{
    internal double TextOffset { get; init; }
    // Точка в помещении размера. AnyPoint — помещения не учитываются; null — центр сегмента вне помещения.
    internal Func<LabelPoint, bool>? StaysInRoom { get; init; } = AnyPoint;

    // Сторона к home после пробы вдоль (центр сегмента был вне помещений): Negative / Positive; иначе None.
    internal AlongDirection RoomAlong { get; init; }

    internal bool HasRoomAlong => RoomAlong is AlongDirection.Negative or AlongDirection.Positive;

    internal bool Roomless => StaysInRoom is null;

    internal static readonly Func<LabelPoint, bool> AnyPoint = static _ => true;

    // Pitch — по рамке; Override > 0 — только для тестов с нештатным шагом.
    internal double RowPitchOverride { get; init; }
    internal double AlongPitchOverride { get; init; }

    internal double RowPitch => RowPitchOverride > 0 ? RowPitchOverride : LabelLayoutConfig.DefaultRowPitch(Height);
    internal double AlongPitch => AlongPitchOverride > 0 ? AlongPitchOverride : LabelLayoutConfig.DefaultAlongPitch(Width);
}

internal sealed record LabelCandidate(LabelPoint Position, LabelQuad Frame, LabelPoint Origin, LabelPoint Elbow, LabelPoint End, bool HasLeader, double AlongShift, int Row, int Step = 0, int Side = 1, string TextKey = "", string CandidateKey = "", double DistanceFromDefault = 0, int AgainstPreferred = 0, int OutOfRoom = 0)
{
    internal XyBox Box => Frame.Bounds;
    internal XyBox Envelope => HasLeader
        ? Box.Union(XyBox.FromCorners(Origin.X, Origin.Y, Elbow.X, Elbow.Y)).Union(XyBox.FromCorners(Elbow.X, Elbow.Y, End.X, End.Y))
        : Box;
    internal double LeaderLength => HasLeader ? (Elbow - Origin).Length + (End - Elbow).Length : 0;
}

internal enum LabelSolveStatus
{
    Feasible,
    Unresolved,
}

internal enum LabelRejectReason
{
    None,
    NoCandidate,
    ObstacleBlocked,
    ApplyMismatch,
    RevitWriteFailure,
}

internal enum LabelApplyStatus
{
    NotApplied,
    AppliedValidated,
    ApplyFailure,
}

internal sealed record LabelComponentPlan(
    IReadOnlyList<string> TextKeys,
    IReadOnlyList<LabelCandidate?> Chosen,
    LabelSolveStatus SearchStatus,
    LabelRejectReason RejectReason = LabelRejectReason.None);

internal sealed record LabelApplyComponentResult(
    LabelApplyStatus Status,
    bool AbortGroup,
    IReadOnlyList<string> UnresolvedTextKeys,
    LabelRejectReason RejectReason = LabelRejectReason.None);

internal sealed record LabelViewApplyResult(bool Succeeded, bool Partial, bool AbortTransaction, int UnresolvedCount, string Message, IReadOnlyList<LabelApplyComponentResult> Components);

// Почему подпись встала именно сюда: сколько мест отклонено и чем первые.
// Blocker −1 — препятствие (стена, колонна, закреплённый текст, размер), иначе Id уже стоящей подписи.
// SwappedWith ≥ 0 — ряды в столбике поменяли с этой подписью (TrySwapColumn).
internal sealed class LabelTrace
{
    internal const int MaxRejected = 8;

    internal LabelRole Role;
    internal int ByObstacle;
    internal int ByPlaced;
    internal int SwappedWith = -1;
    internal readonly List<(LabelCandidate Candidate, int Blocker)> Rejected = [];

    internal int RejectedCount => ByObstacle + ByPlaced;

    internal void Reject(LabelCandidate candidate, int blocker)
    {
        if (blocker < 0)
        {
            ByObstacle++;
        }
        else
        {
            ByPlaced++;
        }

        if (Rejected.Count < MaxRejected)
        {
            Rejected.Add((candidate, blocker));
        }
    }
}

internal sealed record LabelLayoutResult(
    LabelCandidate? [] Placements,
    int UnresolvedCount,
    IReadOnlyList<LabelComponentPlan>? Components = null,
    long ObstacleChecks = 0,
    int CandidateCount = 0,
    long PlacedConflictChecks = 0,
    int OversizedObstacleCount = 0,
    IReadOnlyList<LabelTrace>? Traces = null)
{
    internal IReadOnlyList<LabelComponentPlan> Plans => Components ?? [];
}

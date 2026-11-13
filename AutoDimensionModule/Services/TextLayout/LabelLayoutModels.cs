using Autodesk.Revit.DB;
using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegment(double Length, XYZ TextPosition, VisibleText Text);

internal readonly record struct LabelPoint(double X, double Y)
{
    internal double Length => Math.Sqrt((X * X) + (Y * Y));

    internal double Dot(LabelPoint other) => (X * other.X) + (Y * other.Y);

    internal LabelPoint Perp => new(-Y, X);
    public static LabelPoint operator +(LabelPoint left, LabelPoint right) => new(left.X + right.X, left.Y + right.Y);
    public static LabelPoint operator -(LabelPoint left, LabelPoint right) => new(left.X - right.X, left.Y - right.Y);
    public static LabelPoint operator *(LabelPoint point, double scale) => new(point.X * scale, point.Y * scale);
}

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

    internal bool Intersects(LabelQuad other) =>
        Overlaps(other, Axis) && Overlaps(other, Up) && Overlaps(other, other.Axis) && Overlaps(other, other.Up);

    private bool Overlaps(LabelQuad other, LabelPoint axis) =>
        Math.Abs((other.Center - Center).Dot(axis)) + LabelLayoutConfig.GeometryTolerance < ProjectedRadius(axis) + other.ProjectedRadius(axis);

    private double ProjectedRadius(LabelPoint axis) => (HalfWidth * Math.Abs(Axis.Dot(axis))) + (HalfHeight * Math.Abs(Up.Dot(axis)));
}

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

    internal int LineNeighborIndex { get; init; } = -1;

    internal AlongDirection AlongPreference => Preferred == AlongDirection.None ? Directions : Preferred;

    internal bool IgnoresRoom { get; init; }

    internal bool DirectionFirst { get; init; }

    internal bool DirectionOverRoom { get; init; }

    internal bool GroupEdge { get; init; }

    internal int GroupPartnerIndex { get; init; } = -1;
}

internal sealed record LayoutLabel(int Id, int ChainId, int Sequence, double Length, LabelPoint Origin, LabelPoint DefaultPosition, LabelPoint Along, LabelPoint Normal, double Width, double Height, double BottomPad = 0, string ChainKey = "", int CharCount = 0)
{
    internal double GlyphLift { get; init; }
    internal Func<LabelPoint, bool>? StaysInRoom { get; init; } = AnyPoint;

    internal object? RoomRules { get; init; }
    internal object? HomeRoom { get; init; }

    internal AlongDirection RoomAlong { get; init; }

    internal bool HasRoomAlong => RoomAlong is AlongDirection.Negative or AlongDirection.Positive;

    internal bool Roomless => StaysInRoom is null;

    internal static readonly Func<LabelPoint, bool> AnyPoint = static _ => true;

    internal double RowPitch => LabelLayoutConfig.CalculateDefaultRowPitch(Height);
    internal double AlongPitch => LabelLayoutConfig.CalculateDefaultAlongPitch(Height);
}

internal sealed record LabelCandidate(LabelPoint Position, LabelQuad Frame, LabelPoint Origin, LabelPoint Elbow, LabelPoint End, bool HasLeader, double AlongShift, int Row, int Step = 0, int Side = 1, string TextKey = "", string CandidateKey = "", double DistanceFromDefault = 0, int AgainstPreferred = 0, int OutOfRoom = 0, double Reach = 0)
{
    internal bool IsLineFallback { get; init; }

    internal bool IsPrimaryLine { get; init; }

    internal bool DirectionOverRoom { get; init; }

    internal XyBox Box => Frame.Bounds;
    internal XyBox Envelope => HasLeader
        ? Box.Union(XyBox.FromCorners(Origin.X, Origin.Y, Elbow.X, Elbow.Y)).Union(XyBox.FromCorners(Elbow.X, Elbow.Y, End.X, End.Y))
        : Box;
    internal double LeaderLength => HasLeader ? (Elbow - Origin).Length + (End - Elbow).Length : 0;
}

// Структурный ключ кандидата задаёт ровно те же классы равенства, что и строковый CandidateKey,
// но не требует форматирования строки на каждом обращении к кешу.
internal readonly record struct LabelSlotKey(int Side, int Row, int Step, double AlongShift)
{
    internal static LabelSlotKey Of(LabelCandidate candidate) =>
        new(candidate.Side, candidate.Row, candidate.Step, candidate.AlongShift);
}

internal enum LabelRejectReason
{
    None,
    NoCandidate,
    ObstacleBlocked,
    TextBlocked,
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
    LabelRejectReason RejectReason = LabelRejectReason.None);

internal sealed record LabelApplyComponentResult(
    LabelApplyStatus Status,
    bool AbortGroup,
    IReadOnlyList<string> UnresolvedTextKeys,
    LabelRejectReason RejectReason = LabelRejectReason.None);

internal sealed record LabelViewApplyResult(bool Succeeded, bool Partial, bool AbortTransaction, int UnresolvedCount, string Message, IReadOnlyList<LabelApplyComponentResult> Components);

internal readonly record struct ChainDimensionLine(int ChainId, LabelQuad Frame);

internal readonly record struct LabelObstacle(LabelQuad Frame, string Source);

internal sealed class LabelObstacles
{
    internal LabelObstacles(IReadOnlyList<LabelObstacle> entries)
    {
        Entries = [.. entries];
        Frames = [.. Entries.Select(static obstacle => obstacle.Frame)];
    }

    internal IReadOnlyList<LabelObstacle> Entries { get; }

    internal IReadOnlyList<LabelQuad> Frames { get; }
}

internal sealed class LabelTrace
{
    internal const int MaxRejected = 8;

    internal LabelRole Role;
    internal int ByObstacle;
    internal int ByPlaced;
    internal int ByOtherChain;
    internal int SwappedWith = -1;
    internal int Rank = -1;
    // Пробы только в коллизиях текст-текст: стены и колонны очередь подписей не уравнивают.
    internal int Probes;
    // Подпись решена соседним текстом или рядом раньше, чем проверен сдвиг своей линии.
    internal bool LineFirst;
    internal readonly List<(LabelCandidate Candidate, int Blocker)> Rejected = [];
    internal List<(LabelCandidate Candidate, int Blocker)>? Slots;
    // Log only: TrySwapColumn rejects (Far = the column partner's slot above, Room = worse room).
    internal List<(LabelCandidate Candidate, int Blocker, bool Far, bool Room)>? SwapRejected;

    internal int RejectedCount => ByObstacle + ByPlaced;

    internal static string DescribeObstacles(LabelQuad frame, IReadOnlyList<LabelObstacle> obstacles) =>
        string.Join(" / ", obstacles
            .Where(obstacle => obstacle.Frame.Intersects(frame))
            .Select(static obstacle => obstacle.Source)
            .Distinct());

    internal void RecordRejection(LabelCandidate candidate, int blocker, bool otherChain = false)
    {
        if (blocker < 0)
        {
            ByObstacle++;
        }
        else
        {
            ByPlaced++;
            Probes++;
            ByOtherChain += otherChain ? 1 : 0;
        }

        if (Rejected.Count < MaxRejected)
        {
            Rejected.Add((candidate, blocker));
        }

        (Slots ??= []).Add((candidate, blocker));
    }

    internal static string DescribeSlot(LabelCandidate candidate) =>
        $"row {candidate.Row} step {candidate.Step} side {candidate.Side} along {Math.Sign(candidate.AlongShift)}";
}

internal sealed record LabelLayoutResult(
    LabelCandidate? [] Placements,
    int UnresolvedCount,
    IReadOnlyList<LabelComponentPlan>? Components = null,
    long ObstacleHits = 0,
    int CandidateCount = 0,
    long PlacedConflictChecks = 0,
    int OversizedObstacleCount = 0,
    IReadOnlyList<LabelTrace>? Traces = null)
{
    internal IReadOnlyList<LabelComponentPlan> Plans => Components ?? [];

    // Отсечённая раскладка: U — только доказанная нижняя граница, план точно не лучше лучшего.
    internal bool Truncated { get; init; }
}

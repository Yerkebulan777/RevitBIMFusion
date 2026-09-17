namespace AutoDimensionModule.Services.TextLayout;
internal readonly record struct LabelPoint(double X, double Y)
{
    internal double Length => Math.Sqrt((X * X) + (Y * Y));

    internal double Dot(LabelPoint other) => (X * other.X) + (Y * other.Y);
    public static LabelPoint operator +(LabelPoint left, LabelPoint right) => new(left.X + right.X, left.Y + right.Y);
    public static LabelPoint operator -(LabelPoint left, LabelPoint right) => new(left.X - right.X, left.Y - right.Y);
    public static LabelPoint operator *(LabelPoint point, double scale) => new(point.X * scale, point.Y * scale);
}

internal readonly record struct LabelBox(double MinX, double MinY, double MaxX, double MaxY)
{
    internal bool Intersects(LabelBox other) =>
        MinX + LabelLayoutConfig.GeometryToleranceFt < other.MaxX
        && MaxX - LabelLayoutConfig.GeometryToleranceFt > other.MinX
        && MinY + LabelLayoutConfig.GeometryToleranceFt < other.MaxY
        && MaxY - LabelLayoutConfig.GeometryToleranceFt > other.MinY;

    internal bool BoundsOverlap(LabelBox other) => MinX <= other.MaxX && MaxX >= other.MinX && MinY <= other.MaxY && MaxY >= other.MinY;

    internal LabelBox Union(LabelBox other) => new(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));
    internal LabelBox Expand(double margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);
    internal static LabelBox Between(LabelPoint first, LabelPoint second) => new(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y), Math.Max(first.X, second.X), Math.Max(first.Y, second.Y));
}

internal readonly record struct LabelQuad(LabelPoint A, LabelPoint B, LabelPoint C, LabelPoint D)
{
    internal static LabelQuad FromBox(LabelBox box) => new(
        new LabelPoint(box.MinX, box.MinY),
        new LabelPoint(box.MaxX, box.MinY),
        new LabelPoint(box.MaxX, box.MaxY),
        new LabelPoint(box.MinX, box.MaxY));

    internal bool IsEmpty => A.X == 0 && A.Y == 0 && B.X == 0 && B.Y == 0 && C.X == 0 && C.Y == 0 && D.X == 0 && D.Y == 0;

    internal LabelQuad Shift(LabelPoint delta) => new(A + delta, B + delta, C + delta, D + delta);

    internal bool Overlaps(LabelQuad other) => !Separated(this, other) && !Separated(other, this);

    private static bool Separated(LabelQuad quad, LabelQuad other) =>
        SeparatedAlong(quad, other, quad.B - quad.A)
        || SeparatedAlong(quad, other, quad.C - quad.B)
        || SeparatedAlong(quad, other, quad.D - quad.C)
        || SeparatedAlong(quad, other, quad.A - quad.D);

    private static bool SeparatedAlong(LabelQuad quad, LabelQuad other, LabelPoint edge)
    {
        if (edge.Dot(edge) <= LabelLayoutConfig.GeometryToleranceFt * LabelLayoutConfig.GeometryToleranceFt)
        {
            return false;
        }

        var axis = new LabelPoint(-edge.Y, edge.X);
        Project(quad, axis, out double min, out double max);
        Project(other, axis, out double otherMin, out double otherMax);
        return max <= otherMin + LabelLayoutConfig.GeometryToleranceFt || otherMax <= min + LabelLayoutConfig.GeometryToleranceFt;
    }

    private static void Project(LabelQuad quad, LabelPoint axis, out double min, out double max)
    {
        double a = quad.A.Dot(axis);
        double b = quad.B.Dot(axis);
        double c = quad.C.Dot(axis);
        double d = quad.D.Dot(axis);
        min = Math.Min(Math.Min(a, b), Math.Min(c, d));
        max = Math.Max(Math.Max(a, b), Math.Max(c, d));
    }
}

internal enum LabelKind
{
    Fit,
    TerminalShort,
    InnerShort,
}

[Flags]
internal enum AlongEscape
{
    None = 0,
    Negative = 1,
    Positive = 2,
    Both = Negative | Positive,
}

internal readonly record struct LabelRole(LabelKind Kind, AlongEscape Escape);

internal sealed record LayoutLabel(int Id, int ChainId, int Sequence, double Length, LabelPoint Origin, LabelPoint DefaultPosition, LabelPoint Along, LabelPoint Normal, double Width, double Height, double BottomOffset = 0, double FitClearance = 0, double TerminalGap = 0, double OrderTolerance = 0, string ChainKey = "", double RowPitch = 0, double InnerAlongStep = 0)
{
    internal double TerminalAlongStep { get; init; }
    internal double Pitch => RowPitch > 0 ? RowPitch : Height;
    internal double AlongStep => InnerAlongStep > 0 ? InnerAlongStep : LabelLayoutConfig.InnerAlongStep(Width);
}
// Выноска: Origin → Elbow → End; полка включена в проверку конфликтов.
internal sealed record LabelCandidate(LabelPoint Position, LabelBox Box, LabelPoint Origin, LabelPoint Elbow, LabelPoint End, bool HasLeader, double Offset, int MovedFit, double AlongShift, int Row, int ChainId = 0, int Sequence = 0, double AlongCoordinate = 0, int Phase = 0, int Step = 0, int Side = 1, LabelKind Kind = LabelKind.Fit, string TextKey = "", string CandidateKey = "", LabelQuad Quad = default, double OrderTolerance = 0, bool LeaderPathVerified = true, double DistanceFromDefault = 0)
{
    internal LabelBox Envelope => HasLeader ? Box.Union(LabelBox.Between(Origin, Elbow)).Union(LabelBox.Between(Elbow, End)) : Box;
    internal double LeaderLength => HasLeader ? (Elbow - Origin).Length + (End - Elbow).Length : 0;
    internal LabelQuad TextQuad => Quad.IsEmpty ? LabelQuad.FromBox(Box) : Quad;
}

internal enum LabelSolveStatus
{
    Optimal,
    Feasible,
    FeasibleTimeLimited,
    UnresolvedCandidateSet,
    UnresolvedTimeLimit,
    UnresolvedResourceLimit,
    UnresolvedSearch,
    InvalidInput,
}

internal enum LabelRejectReason
{
    None,
    NoCandidate,
    ObstacleBlocked,
    PairConflict,
    OrderConstraint,
    TimeLimit,
    NodeLimit,
    CandidateLimit,
    ApplyMismatch,
    RevitWriteFailure,
}

internal enum LabelApplyStatus
{
    NotApplied,
    AppliedValidated,
    ApplyFailure,
    ResetToStaff,
}

internal sealed record LabelTextDiagnostic(
    string TextKey,
    LabelKind Role,
    int CandidatesGenerated,
    int CandidatesRejectedByObstacle,
    int CandidatesRejectedByLabel,
    string SelectedCandidate,
    double DistanceFromDefault,
    int Side,
    int Row,
    int Phase,
    double LeaderLength,
    string ComponentKey,
    LabelSolveStatus SolveStatus,
    long VisitedNodes,
    double ElapsedMs,
    LabelRejectReason RejectReason,
    IReadOnlyList<LabelBox> RejectedBoxes);

internal sealed record LabelSolveResult(int[] Choices, LabelSolveStatus Status, long VisitedNodes, int ProvenObjectivePrefix = 0, bool PreferencesUnproven = false, string UnprovenReason = "", LabelRejectReason RejectReason = LabelRejectReason.None);
internal sealed record LabelComponentPlan(string ComponentKey, IReadOnlyList<string> TextKeys, IReadOnlyList<LabelCandidate?> Chosen, LabelSolveStatus SearchStatus, bool PreferencesUnproven, int ProvenObjectivePrefix = 0, long VisitedNodes = 0, string UnprovenReason = "", LabelRejectReason RejectReason = LabelRejectReason.None, IReadOnlyList<LabelTextDiagnostic>? Diagnostics = null);
internal sealed record LabelApplyComponentResult(string ComponentKey, LabelApplyStatus Status, bool PreferencesUnproven, bool RestoreFailed, IReadOnlyList<string> UnresolvedTextKeys, bool LeaderPathUnverified = false, string UnprovenReason = "", LabelSolveStatus SearchStatus = LabelSolveStatus.Feasible, LabelRejectReason RejectReason = LabelRejectReason.None);
internal sealed record LabelViewApplyResult(bool Succeeded, bool Partial, bool AbortTransaction, int UnresolvedCount, bool PreferencesUnproven, string Message, IReadOnlyList<LabelApplyComponentResult> Components);
internal sealed record LabelLayoutResult(LabelCandidate? [] Placements, int UnresolvedCount, int LimitedGroups, long VisitedNodes, bool PreferencesUnproven = false, IReadOnlyList<LabelComponentPlan>? Components = null, IReadOnlyList<LabelTextDiagnostic>? Diagnostics = null)
{
    internal IReadOnlyList<LabelComponentPlan> Plans => Components ?? [];
    internal IReadOnlyList<LabelTextDiagnostic> Records => Diagnostics ?? [];
}

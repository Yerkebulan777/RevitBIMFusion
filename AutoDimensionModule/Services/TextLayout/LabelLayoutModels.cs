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

    private static bool Separated(LabelQuad quad, LabelQuad other)
    {
        LabelPoint[] corners = [quad.A, quad.B, quad.C, quad.D];
        LabelPoint[] otherCorners = [other.A, other.B, other.C, other.D];
        LabelPoint[] edges = [quad.B - quad.A, quad.C - quad.B, quad.D - quad.C, quad.A - quad.D];
        for (int i = 0; i < 4; i++)
        {
            LabelPoint edge = edges[i];
            if (edge.Length <= LabelLayoutConfig.GeometryToleranceFt)
            {
                continue;
            }

            var axis = new LabelPoint(-edge.Y, edge.X);
            Project(corners, axis, out double min, out double max);
            Project(otherCorners, axis, out double otherMin, out double otherMax);
            if (max <= otherMin + LabelLayoutConfig.GeometryToleranceFt || otherMax <= min + LabelLayoutConfig.GeometryToleranceFt)
            {
                return true;
            }
        }

        return false;
    }

    private static void Project(LabelPoint[] corners, LabelPoint axis, out double min, out double max)
    {
        min = corners[0].Dot(axis);
        max = min;
        for (int i = 1; i < corners.Length; i++)
        {
            double value = corners[i].Dot(axis);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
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
    internal double Pitch => RowPitch > 0 ? RowPitch : Height;
    internal double AlongStep => InnerAlongStep > 0 ? InnerAlongStep : LabelLayoutConfig.InnerAlongStep(Width, Height);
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
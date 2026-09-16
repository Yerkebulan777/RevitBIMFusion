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
    internal bool Intersects(LabelBox other) => MinX <= other.MaxX && MaxX >= other.MinX && MinY <= other.MaxY && MaxY >= other.MinY;
    internal LabelBox Union(LabelBox other) => new(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));
    internal LabelBox Expand(double margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);
    internal static LabelBox Between(LabelPoint first, LabelPoint second) => new(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y), Math.Max(first.X, second.X), Math.Max(first.Y, second.Y));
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

internal sealed record LayoutLabel(int Id, int ChainId, int Sequence, double Length, LabelPoint Origin, LabelPoint DefaultPosition, LabelPoint Along, LabelPoint Normal, double Width, double Height, double BottomOffset = 0, double FitClearance = 0, double TerminalGap = 0, string ChainKey = "");
// Выноска: Origin → Elbow → End; полка включена в проверку конфликтов.
internal sealed record LabelCandidate(LabelPoint Position, LabelBox Box, LabelPoint Origin, LabelPoint Elbow, LabelPoint End, bool HasLeader, double Offset, int MovedFit, double AlongShift, int Row, int ChainId = 0, int Sequence = 0, double AlongCoordinate = 0, int Phase = 0, int Step = 0, int Side = 1, LabelKind Kind = LabelKind.Fit, string TextKey = "", string CandidateKey = "")
{
    internal LabelBox Envelope => HasLeader ? Box.Union(LabelBox.Between(Origin, Elbow)).Union(LabelBox.Between(Elbow, End)) : Box;
    internal double LeaderLength => HasLeader ? (Elbow - Origin).Length + (End - Elbow).Length : 0;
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

internal enum LabelApplyStatus
{
    NotApplied,
    AppliedValidated,
    ApplyFailure,
}

internal sealed record LabelSolveResult(int[] Choices, LabelSolveStatus Status, long VisitedNodes, int ProvenObjectivePrefix = 0, bool PreferencesUnproven = false);
internal sealed record LabelComponentPlan(string ComponentKey, IReadOnlyList<string> TextKeys, IReadOnlyList<LabelCandidate?> Chosen, LabelSolveStatus SearchStatus, bool PreferencesUnproven);
internal sealed record LabelApplyComponentResult(string ComponentKey, LabelApplyStatus Status, bool PreferencesUnproven, bool RestoreFailed, IReadOnlyList<string> UnresolvedTextKeys);
internal sealed record LabelViewApplyResult(bool Succeeded, bool Partial, bool AbortTransaction, int UnresolvedCount, bool PreferencesUnproven, string Message, IReadOnlyList<LabelApplyComponentResult> Components);
internal sealed record LabelLayoutResult(LabelCandidate? [] Placements, int UnresolvedCount, int LimitedGroups, long VisitedNodes, bool PreferencesUnproven = false, IReadOnlyList<LabelComponentPlan>? Components = null)
{
    internal IReadOnlyList<LabelComponentPlan> Plans => Components ?? [];
}
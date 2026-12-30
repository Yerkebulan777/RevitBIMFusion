using System.Globalization;

namespace AutoDimensionModule.TextLayout;

internal static class LabelCandidates
{
    private readonly record struct Slot(int Row, int Step, int Sign, int Side, double Along = double.NaN, bool IsNeighborLine = false);

    private readonly record struct RowSpec(int Side, int Row, int MaxStep);

    private readonly record struct StepRange(int First, int Last);

    private readonly record struct CandidateGeometry(LabelPoint Position, int Row, int Step, int Side, double? Reach = null, string? CandidateKey = null);

    private static readonly RowSpec[] FitAndChainEndRows =
    [
        new(1, 1, 5), new(-1, 1, 5),
        new(1, 2, 5), new(-1, 2, 5),
        new(1, 3, 5), new(-1, 3, 5),
    ];

    private static readonly RowSpec[] ShortRaisedRows =
    [
        .. FitAndChainEndRows,
        new(1, 4, LabelLayoutConfig.FarRowMaxAlongSteps), new(1, 5, LabelLayoutConfig.FarRowMaxAlongSteps),
    ];

    internal static IReadOnlyList<LabelCandidate> BuildCandidates(LayoutLabel label, LabelRole role) =>
        [.. EnumerateCandidates(label, role, created: null)];

    internal static IEnumerable<LabelCandidate> EnumerateCandidates(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        string textKey = BuildTextKey(label);
        int rank = 0;
        foreach (Slot slot in EnumerateSlots(label, role))
        {
            yield return GetOrCreate(label, textKey, slot, rank++, created);
        }
    }

    // Порядок предпочтения целиком: чем раньше слот, тем раньше он проверяется.
    private static IEnumerable<Slot> EnumerateSlots(LayoutLabel label, LabelRole role)
    {
        int sign = role.AlongPreference == AlongDirection.Negative ? -1 : 1;
        if (role.IsFit)
        {
            return EnumerateFitSlots(label, role, sign);
        }

        return role.Kind == LabelKind.EdgeShort
            ? EnumerateChainEndSlots(role, sign)
            : NeighborLineSlots(role, sign).Concat(RaisedSlots(ShortRaisedRows, sign));
    }

    private static IEnumerable<Slot> EnumerateFitSlots(LayoutLabel label, LabelRole role, int sign)
    {
        yield return new Slot(0, 0, 0, 1);

        double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
        double halfSlack = (label.Length - label.Width) * 0.5;
        int[] directions = [sign, -sign];
        var fitted = new HashSet<(int Sign, int Step)>();
        foreach (StepRange range in new StepRange[] { new(1, 3), new(4, 5), new(6, 7), new(8, 9) })
        {
            double maxShift = halfSlack - LabelLayoutConfig.CalculateFitSegmentEndGap(range.First);
            foreach (int direction in directions)
            {
                foreach (Slot slot in AlongLine(0, 1, direction, range.First, range.Last))
                {
                    if (FitsAlongSegment(defaultAlong, maxShift, GetSlotAlong(label, slot)))
                    {
                        fitted.Add((direction, slot.Step));
                        yield return slot;
                    }
                }
            }
        }

        // If even step 1 overshoots a short FitMedium segment, slide to segment end (50 mm gap) before spilling/leaving the line.
        double nearMaxShift = halfSlack - LabelLayoutConfig.CalculateFitSegmentEndGap(1);
        foreach (int direction in directions)
        {
            double room = nearMaxShift - (direction * defaultAlong);
            if (!fitted.Contains((direction, 1)) && room > LabelLayoutConfig.GeometryTolerance)
            {
                yield return new Slot(0, 1, direction, 1, direction * room);
            }
        }

        foreach (Slot slot in NeighborLineSlots(role, sign).Where(slot => !fitted.Contains((slot.Sign, slot.Step))))
        {
            yield return slot;
        }

        foreach (Slot slot in RaisedSlots(FitAndChainEndRows, sign))
        {
            yield return slot;
        }
    }

    private static IEnumerable<Slot> EnumerateChainEndSlots(LabelRole role, int sign)
    {
        if (role.Directions == AlongDirection.Both)
        {
            return NearThenFar(0, 1, sign, LabelLayoutConfig.ChainEndMaxAlongSteps).Concat(RaisedSlots(FitAndChainEndRows, sign));
        }

        int outward = role.Directions == AlongDirection.Negative ? -1 : 1;
        IEnumerable<Slot> inward = role.LineDirections != AlongDirection.None
            ? AlongLine(0, 1, -outward, 1, LabelLayoutConfig.NeighborFitAlongSteps, isNeighborLine: true)
            : [];
        // Raised rows at a chain end probe inward (toward chain center) first to keep leaders inside the chain span.
        return AlongLine(0, 1, outward, 1, LabelLayoutConfig.BandAlongSteps)
            .Concat(inward)
            .Concat(AlongLine(0, 1, outward, LabelLayoutConfig.BandAlongSteps + 1, LabelLayoutConfig.ChainEndMaxAlongSteps))
            .Concat(RaisedSlots(FitAndChainEndRows, -outward));
    }

    // Слоты на соседнем отрезке своей линии, только в сторону длинных соседей.
    private static IEnumerable<Slot> NeighborLineSlots(LabelRole role, int sign) =>
        new[] { sign, -sign }
            .Where(direction => (role.LineDirections & (direction < 0 ? AlongDirection.Negative : AlongDirection.Positive)) != 0)
            .SelectMany(static direction => AlongLine(0, 1, direction, 1, LabelLayoutConfig.NeighborFitAlongSteps, isNeighborLine: true));

    private static IEnumerable<Slot> RaisedSlots(RowSpec[] rows, int sign) =>
        rows.SelectMany(row => NearThenFar(row.Row, row.Side, sign, row.MaxStep));

    // Сначала ближние шаги в обе стороны, потом дальние в обе стороны.
    private static IEnumerable<Slot> NearThenFar(int row, int side, int sign, int maxStep)
    {
        int near = Math.Min(LabelLayoutConfig.BandAlongSteps, maxStep);
        return AlongLine(row, side, sign, 1, near)
            .Concat(AlongLine(row, side, -sign, 1, near))
            .Concat(AlongLine(row, side, sign, near + 1, maxStep))
            .Concat(AlongLine(row, side, -sign, near + 1, maxStep));
    }

    private static IEnumerable<Slot> AlongLine(int row, int side, int sign, int first, int last, bool isNeighborLine = false)
    {
        for (int step = first; step <= last; step++)
        {
            yield return new Slot(row, step, sign, side, IsNeighborLine: isNeighborLine);
        }
    }

    internal static LabelCandidate CreateDefaultCandidate(LayoutLabel label) =>
        CreateCandidate(label, BuildTextKey(label), new CandidateGeometry(label.DefaultPosition, 0, 0, 1));

    internal static bool FitsAlongSegment(LayoutLabel label, double shift, int step = 1) =>
        FitsAlongSegment((label.DefaultPosition - label.Origin).Dot(label.Along),
            ((label.Length - label.Width) * 0.5) - LabelLayoutConfig.CalculateFitSegmentEndGap(step), shift);

    private static bool FitsAlongSegment(double defaultAlong, double maxShift, double shift) =>
        Math.Abs(defaultAlong + shift) <= maxShift + LabelLayoutConfig.GeometryTolerance;

    internal static LabelCandidate RebaseCandidate(LayoutLabel label, LabelCandidate candidate, LabelPoint position) =>
        CreateCandidate(label, BuildTextKey(label), new CandidateGeometry(position, candidate.Row, candidate.Step, candidate.Side, Reach: candidate.Reach, CandidateKey: candidate.CandidateKey)) with
        {
            IsNeighborLine = candidate.IsNeighborLine,
            PreferenceRank = candidate.PreferenceRank,
        };

    internal static LabelCandidate CreateColumnCandidate(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        return CreateCandidate(label, BuildTextKey(label), new CandidateGeometry(PositionAt(label, shift, locked.Side, row), row, locked.Step, locked.Side));
    }

    internal static IEnumerable<LabelCandidate> EnumerateHerringboneCandidates(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        yield return CreateColumnCandidate(label, locked, row, shift);

        double pitch = label.AlongPitch;
        double positive = shift + pitch;
        double negative = shift - pitch;
        bool preferPositive = CalculateAlongFromOrigin(label, positive) <= CalculateAlongFromOrigin(label, negative);
        yield return CreateColumnCandidate(label, locked, row, preferPositive ? positive : negative);
        yield return CreateColumnCandidate(label, locked, row, preferPositive ? negative : positive);
    }

    // Лестница «столбик/ёлочка» над якорем — единственное место, где задан порядок шагов над чужим слотом:
    // фаза столбиков на сдвиге якоря по рядам firstRow..lastRow, затем ёлочка на ±pitch по тем же рядам
    // (ближе к началу своей линии — раньше). Нулевые сдвиги — не шаги: позиция не менялась.
    // Вызов с firstRow == lastRow даёт порядок одного ряда: столбик, потом ёлочка; счётчик свободных мест
    // и первый поиск читают один и тот же порядок через EnumerateAnchorStackCandidates.
    internal static IEnumerable<(LabelCandidate Candidate, bool IsColumn)> EnumerateStackLadder(
        LayoutLabel label, LabelCandidate anchor, int firstRow, int lastRow, double? alongShift = null)
    {
        double shift = alongShift ?? anchor.AlongShift;
        if (Math.Abs(shift) > LabelLayoutConfig.GeometryTolerance)
        {
            for (int row = firstRow; row <= lastRow; row++)
            {
                yield return (CreateColumnCandidate(label, anchor, row, shift), true);
            }
        }

        for (int row = firstRow; row <= lastRow; row++)
        {
            // Столбик на сдвиге якоря уже отдала фаза столбиков.
            foreach (LabelCandidate herringbone in EnumerateHerringboneCandidates(label, anchor, row, shift).Skip(1))
            {
                if (Math.Abs(herringbone.AlongShift) > LabelLayoutConfig.GeometryTolerance)
                {
                    yield return (herringbone, false);
                }
            }
        }
    }

    // Места ближе текущего хотя бы на шаг вдоль линии: сначала своя сторона, на каждой от ближних к дальним.
    // Сдвиг начинается с ширины текста, как у обычных слотов, но растёт мельче. Со своей стороны на обратную не уходит.
    internal static IEnumerable<LabelCandidate> EnumerateCloser(LayoutLabel label, LabelCandidate current)
    {
        double limit = (current.Position - label.DefaultPosition).Length - label.AlongPitch;
        double pullStep = LabelLayoutConfig.PullStepHeightFactor * label.Height;
        int[] sides = current.Side > 0 ? [1] : [1, -1];
        var spots = new List<(double Distance, int Row, double Along)>();
        for (int row = 1; row <= current.Row; row++)
        {
            double across = LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch);
            for (int step = 1; ; step++)
            {
                double along = LabelLayoutConfig.CalculateAlongOffset(step, label.Width, pullStep);
                double spotDistance = RoundPreference(Math.Sqrt((along * along) + (across * across)));
                if (spotDistance > limit)
                {
                    break;
                }

                spots.Add((spotDistance, row, along));
                spots.Add((spotDistance, row, -along));
            }
        }

        // При равном расстоянии — сдвиг в ту же сторону, что и сейчас.
        var ordered = spots.OrderBy(static spot => spot.Distance).ThenByDescending(spot => spot.Along * current.AlongShift).ToList();
        string textKey = BuildTextKey(label);
        return sides.SelectMany(side => ordered.Select(spot =>
            CreateCandidate(label, textKey, new CandidateGeometry(PositionAt(label, spot.Along, side, spot.Row), spot.Row, current.Step, side))));
    }

    private static double CalculateAlongFromOrigin(LayoutLabel label, double alongShift) =>
        Math.Abs(RoundPreference((label.DefaultPosition - label.Origin).Dot(label.Along)) + alongShift);

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right)
    {
        int order = left.PreferenceRank.CompareTo(right.PreferenceRank);
        return order != 0 ? order : string.CompareOrdinal(left.CandidateKey, right.CandidateKey);
    }

    private static double GetSlotAlong(LayoutLabel label, Slot slot) =>
        double.IsNaN(slot.Along) ? slot.Sign * LabelLayoutConfig.CalculateAlongOffset(slot.Step, label.Width, label.AlongPitch) : slot.Along;

    private static LabelCandidate GetOrCreate(LayoutLabel label, string textKey, Slot slot, int rank, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        LabelPoint position = PositionAt(label, GetSlotAlong(label, slot), slot.Side, slot.Row);
        var key = new LabelSlotKey(slot.Side, slot.Row, slot.Step, RoundPreference((position - label.DefaultPosition).Dot(label.Along)));
        if (created != null && created.TryGetValue(key, out LabelCandidate? cached))
        {
            return cached;
        }

        var spec = new CandidateGeometry(position, slot.Row, slot.Step, slot.Side, CandidateKey: BuildCandidateKey(key));
        LabelCandidate candidate = CreateCandidate(label, textKey, spec) with
        {
            IsNeighborLine = slot.IsNeighborLine,
            PreferenceRank = rank,
        };
        created?.Add(key, candidate);
        return candidate;
    }

    private static double CalculateReachFromOrigin(LayoutLabel label, double along, int row)
    {
        if (!(label.RowPitch > LabelLayoutConfig.GeometryTolerance))
        {
            return 0;
        }

        return Math.Round(Math.Sqrt((along * along) + Math.Pow(LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch), 2)) / label.RowPitch, 6);
    }

    private static LabelPoint GetFrameCenter(LayoutLabel label, LabelPoint position) =>
        position + (label.Along.Perp * (label.GlyphLift - label.BottomPad + (label.Height / 2)));

    private static string BuildCandidateKey(int side, int row, int step, double alongShift) =>
        BuildCandidateKey(new LabelSlotKey(side, row, step, RoundPreference(alongShift)));

    private static string BuildCandidateKey(LabelSlotKey key) =>
        $"{key.Side}:{key.Row}:{key.Step}:{key.AlongShift.ToString("G17", CultureInfo.InvariantCulture)}";

    private static double RoundPreference(double value)
    {
        double rounded = Math.Round(value, 9);
        return rounded == 0 ? 0 : rounded;
    }

    private static LabelPoint PositionAt(LayoutLabel label, double along, int side, int row) =>
        label.DefaultPosition + (label.Along * along) + (label.Normal * (side * LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch)));

    private static void CalculateLeaderShelf(LayoutLabel label, LabelPoint position, out LabelPoint elbow, out LabelPoint end)
    {
        var halfWidth = label.Along * (label.Width * 0.5);
        var left = position - halfWidth;
        var right = position + halfWidth;
        LabelPoint fromOrigin = position - label.Origin;
        bool leftNearer = RoundPreference((fromOrigin - halfWidth).Length) <= RoundPreference((fromOrigin + halfWidth).Length);
        elbow = leftNearer ? left : right;
        end = leftNearer ? right : left;
    }

    private static LabelCandidate CreateCandidate(LayoutLabel label, string textKey, CandidateGeometry spec)
    {
        CalculateLeaderShelf(label, spec.Position, out LabelPoint elbow, out LabelPoint end);
        var center = GetFrameCenter(label, spec.Position);
        var frame = new LabelQuad(center, label.Along, label.Width / 2, label.Height / 2);
        var displacement = spec.Position - label.DefaultPosition;
        var alongShift = RoundPreference(displacement.Dot(label.Along));
        var offset = Math.Abs(displacement.Dot(label.Normal));
        bool moved = offset > LabelLayoutConfig.GeometryTolerance || Math.Abs(alongShift) > LabelLayoutConfig.GeometryTolerance;
        string key = spec.CandidateKey ?? BuildCandidateKey(spec.Side, spec.Row, spec.Step, alongShift);
        return new LabelCandidate(spec.Position, frame, label.Origin, elbow, end, moved, alongShift, spec.Row, spec.Step, spec.Side, textKey, key, Reach: spec.Reach ?? CalculateReachFromOrigin(label, (spec.Position - label.Origin).Dot(label.Along), spec.Row));
    }

    internal static string BuildTextKey(LayoutLabel label)
    {
        string sequence = label.Sequence.ToString(CultureInfo.InvariantCulture);
        if (label.ChainKey.Length > 0)
        {
            return label.ChainKey + ":" + sequence;
        }

        return string.Join(":",
            label.Origin.X.ToString("G17", CultureInfo.InvariantCulture),
            label.Origin.Y.ToString("G17", CultureInfo.InvariantCulture),
            label.Along.X.ToString("G17", CultureInfo.InvariantCulture),
            label.Along.Y.ToString("G17", CultureInfo.InvariantCulture),
            sequence);
    }
}

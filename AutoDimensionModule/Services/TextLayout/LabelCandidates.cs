using System.Globalization;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelCandidates
{
    private readonly record struct Slot(int Row, int Step, int Sign, int Side, double Along = double.NaN, bool IsNeighborLine = false);

    private readonly record struct RowSpec(int Side, int Row, int MaxStep);

    private readonly record struct StepRange(int First, int Last);

    private readonly record struct CandidateGeometry(LabelPoint Position, int Row, int Step, int Side, int Sign = 0, AlongDirection Preferred = AlongDirection.None, double? Reach = null, string? CandidateKey = null);

    private sealed class CandidatePool(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        internal LayoutLabel Label { get; } = label;
        internal LabelRole Role { get; } = role;
        internal string TextKey { get; } = BuildTextKey(label);
        internal AlongDirection Preferred { get; } = role.AlongPreference;
        internal int PrimarySign { get; } = role.AlongPreference == AlongDirection.Negative ? -1 : 1;
        internal int SecondarySign { get; } = role.AlongPreference == AlongDirection.Negative ? 1 : -1;
        internal Dictionary<LabelSlotKey, LabelCandidate>? Created { get; } = created;
        internal int Rank;
    }

    private static readonly RowSpec[] FitAndChainEndRows =
    [
        new(1, 1, 5), new(-1, 1, 5),
        new(1, 2, 5), new(-1, 2, 5),
        new(1, 3, 5), new(-1, 3, 5),
    ];

    private static readonly RowSpec[] ShortRaisedRows =
    [
        new(1, 1, 5), new(-1, 1, 5),
        new(1, 2, 5), new(1, 3, 5),
        new(1, 4, LabelLayoutConfig.FarRowMaxAlongSteps), new(1, 5, LabelLayoutConfig.FarRowMaxAlongSteps),
        new(-1, 2, LabelLayoutConfig.FarRowMaxAlongSteps), new(-1, 3, LabelLayoutConfig.FarRowMaxAlongSteps),
    ];

    internal static IReadOnlyList<LabelCandidate> BuildCandidates(LayoutLabel label, LabelRole role) =>
        [.. EnumerateCandidates(label, role, created: null)];

    internal static IEnumerable<LabelCandidate> EnumerateCandidates(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        var pool = new CandidatePool(label, role, created);
        if (role.IsFit)
        {
            var staff = new Slot(0, 0, 0, 1);
            yield return GetOrCreate(pool, staff, CalculateSlotPosition(label, staff));
        }

        IEnumerable<LabelCandidate> rest = role.IsFit ? EnumerateFitCandidates(pool)
            : role.Kind == LabelKind.ChainEndShort ? EnumerateChainEndCandidates(pool)
            : EnumerateShortCandidates(pool);
        foreach (LabelCandidate candidate in rest)
        {
            yield return candidate;
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateFitCandidates(CandidatePool pool)
    {
        LayoutLabel label = pool.Label;
        double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
        double halfSlack = (label.Length - label.Width) * 0.5;
        bool primaryFirstFitted = false;
        bool secondaryFirstFitted = false;
        var emittedSteps = new HashSet<(int Sign, int Step)>();

        foreach (StepRange range in new StepRange[] { new(1, 3), new(4, 5), new(6, 7), new(8, 9) })
        {
            double maxShift = halfSlack - LabelLayoutConfig.CalculateFitSegmentEndGap(range.First);
            var band = new List<Slot>();
            CollectFittingSteps(range, pool.PrimarySign, maxShift, ref primaryFirstFitted);
            CollectFittingSteps(range, pool.SecondarySign, maxShift, ref secondaryFirstFitted);
            foreach (LabelCandidate candidate in MaterializeBand(pool, band))
            {
                yield return candidate;
            }

            void CollectFittingSteps(StepRange stepRange, int sign, double limit, ref bool firstFitted)
            {
                for (int s = stepRange.First; s <= stepRange.Last; s++)
                {
                    double shift = LabelLayoutConfig.CalculateAlongOffset(s, label.Width, label.AlongPitch);
                    if (!FitsAlongSegment(defaultAlong, limit, sign * shift))
                    {
                        continue;
                    }

                    band.Add(new Slot(0, s, sign, 1));
                    emittedSteps.Add((sign, s));
                    firstFitted |= s == 1;
                }
            }
        }

        // If even step 1 overshoots a short FitMedium segment, slide to segment end (50 mm gap) before spilling/leaving the line.
        double nearMaxShift = halfSlack - LabelLayoutConfig.CalculateFitSegmentEndGap(1);
        var endSlots = new List<Slot>(2);
        AddSegmentEndSlot(endSlots, pool.PrimarySign, nearMaxShift + (pool.PrimarySign == -1 ? defaultAlong : -defaultAlong), primaryFirstFitted);
        AddSegmentEndSlot(endSlots, pool.SecondarySign, nearMaxShift + (pool.SecondarySign == -1 ? defaultAlong : -defaultAlong), secondaryFirstFitted);
        foreach (LabelCandidate candidate in MaterializeBand(pool, endSlots))
        {
            yield return candidate;
        }

        if (pool.Role.LineDirections != AlongDirection.None)
        {
            var spill = new List<Slot>();
            foreach (int sign in EnumerateMatchingSigns(pool.Role.LineDirections, pool.PrimarySign, pool.SecondarySign))
            {
                for (int s = 1; s <= LabelLayoutConfig.NeighborFitAlongSteps; s++)
                {
                    if (!emittedSteps.Contains((sign, s)))
                    {
                        spill.Add(new Slot(0, s, sign, 1, IsNeighborLine: true));
                    }
                }
            }

            foreach (LabelCandidate candidate in MaterializeBand(pool, spill))
            {
                yield return candidate;
            }
        }

        foreach (LabelCandidate candidate in EnumerateRaisedRows(pool, FitAndChainEndRows, pool.PrimarySign))
        {
            yield return candidate;
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateChainEndCandidates(CandidatePool pool)
    {
        if (pool.Role.Directions == AlongDirection.Both)
        {
            foreach (LabelCandidate candidate in MaterializeBand(pool, BuildBandSlots(0, new(1, 3), 1, pool.PrimarySign)))
            {
                yield return candidate;
            }

            foreach (LabelCandidate candidate in MaterializeBand(pool, BuildBandSlots(0, new(4, LabelLayoutConfig.ChainEndMaxAlongSteps), 1, pool.PrimarySign)))
            {
                yield return candidate;
            }
        }
        else
        {
            int outwardSign = pool.Role.Directions == AlongDirection.Negative ? -1 : 1;
            foreach (LabelCandidate candidate in MaterializeBand(pool, BuildSingleSideSlots(0, new(1, 3), outwardSign)))
            {
                yield return candidate;
            }

            if (pool.Role.LineDirections != AlongDirection.None)
            {
                foreach (LabelCandidate candidate in MaterializeBand(pool, BuildSingleSideSlots(0, new(1, LabelLayoutConfig.NeighborFitAlongSteps), -outwardSign, isNeighborLine: true)))
                {
                    yield return candidate;
                }
            }

            foreach (LabelCandidate candidate in MaterializeBand(pool, BuildSingleSideSlots(0, new(4, LabelLayoutConfig.ChainEndMaxAlongSteps), outwardSign)))
            {
                yield return candidate;
            }
        }

        // Raised rows at a chain end probe inward (toward chain center) first to keep leaders inside the chain span.
        int raisedPrimarySign = pool.Role.Directions == AlongDirection.Both ? pool.PrimarySign : -(pool.Role.Directions == AlongDirection.Negative ? -1 : 1);
        foreach (LabelCandidate candidate in EnumerateRaisedRows(pool, FitAndChainEndRows, raisedPrimarySign))
        {
            yield return candidate;
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateShortCandidates(CandidatePool pool)
    {
        if (pool.Role.LineDirections != AlongDirection.None)
        {
            var lineSlots = new List<Slot>();
            foreach (int sign in EnumerateMatchingSigns(pool.Role.LineDirections, pool.PrimarySign, pool.SecondarySign))
            {
                for (int s = 1; s <= LabelLayoutConfig.NeighborFitAlongSteps; s++)
                {
                    lineSlots.Add(new Slot(0, s, sign, 1, IsNeighborLine: true));
                }
            }

            foreach (LabelCandidate candidate in MaterializeBand(pool, lineSlots))
            {
                yield return candidate;
            }
        }

        foreach (LabelCandidate candidate in EnumerateRaisedRows(pool, ShortRaisedRows, pool.PrimarySign))
        {
            yield return candidate;
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateRaisedRows(CandidatePool pool, RowSpec[] rows, int primarySign)
    {
        foreach (RowSpec row in rows)
        {
            int nearLast = Math.Min(LabelLayoutConfig.BandAlongSteps, row.MaxStep);
            foreach (LabelCandidate candidate in MaterializeBand(pool, BuildBandSlots(row.Row, new(1, nearLast), row.Side, primarySign)))
            {
                yield return candidate;
            }

            if (row.MaxStep > LabelLayoutConfig.BandAlongSteps)
            {
                foreach (LabelCandidate candidate in MaterializeBand(pool, BuildBandSlots(row.Row, new(LabelLayoutConfig.BandAlongSteps + 1, row.MaxStep), row.Side, primarySign)))
                {
                    yield return candidate;
                }
            }
        }
    }

    private static List<Slot> BuildBandSlots(int row, StepRange steps, int side, int primarySign)
    {
        int secondarySign = -primarySign;
        var slots = new List<Slot>((steps.Last - steps.First + 1) * 2);
        for (int s = steps.First; s <= steps.Last; s++)
        {
            slots.Add(new Slot(row, s, primarySign, side));
        }

        for (int s = steps.First; s <= steps.Last; s++)
        {
            slots.Add(new Slot(row, s, secondarySign, side));
        }

        return slots;
    }

    private static List<Slot> BuildSingleSideSlots(int row, StepRange steps, int sign, bool isNeighborLine = false)
    {
        var slots = new List<Slot>(steps.Last - steps.First + 1);
        for (int s = steps.First; s <= steps.Last; s++)
        {
            slots.Add(new Slot(row, s, sign, 1, IsNeighborLine: isNeighborLine));
        }

        return slots;
    }

    private static IEnumerable<int> EnumerateMatchingSigns(AlongDirection directions, int primarySign, int secondarySign)
    {
        AlongDirection primaryDir = primarySign < 0 ? AlongDirection.Negative : AlongDirection.Positive;
        AlongDirection secondaryDir = secondarySign < 0 ? AlongDirection.Negative : AlongDirection.Positive;
        if ((directions & primaryDir) != 0)
        {
            yield return primarySign;
        }

        if ((directions & secondaryDir) != 0)
        {
            yield return secondarySign;
        }
    }

    private static IEnumerable<LabelCandidate> MaterializeBand(CandidatePool pool, List<Slot> band)
    {
        for (int i = 0; i < band.Count; i++)
        {
            Slot slot = band[i];
            yield return GetOrCreate(pool, slot, CalculateSlotPosition(pool.Label, slot));
        }
    }

    private static void AddSegmentEndSlot(List<Slot> slots, int sign, double room, bool firstFitted)
    {
        if (!firstFitted && room > LabelLayoutConfig.GeometryTolerance)
        {
            slots.Add(new Slot(0, 1, sign, 1, sign * room));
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
            AgainstPreferred = candidate.AgainstPreferred,
            IsNeighborLine = candidate.IsNeighborLine,
            PreferenceRank = candidate.PreferenceRank,
        };

    internal static LabelCandidate CreateColumnCandidate(LayoutLabel label, LabelCandidate locked, int row, double? alongShift = null)
    {
        double shift = alongShift ?? locked.AlongShift;
        LabelPoint position = label.DefaultPosition
            + (label.Along * shift)
            + (label.Normal * (locked.Side * LabelLayoutConfig.CalculateRowOffset(row, label.Height, label.RowPitch)));
        int sign = shift < -LabelLayoutConfig.GeometryTolerance ? -1 : Math.Abs(shift) <= LabelLayoutConfig.GeometryTolerance ? 0 : 1;
        return CreateCandidate(label, BuildTextKey(label), new CandidateGeometry(position, row, locked.Step, locked.Side, sign));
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

    private static double CalculateAlongFromOrigin(LayoutLabel label, double alongShift) =>
        Math.Abs(RoundPreference((label.DefaultPosition - label.Origin).Dot(label.Along)) + alongShift);

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right)
    {
        int order = left.PreferenceRank.CompareTo(right.PreferenceRank);
        return order != 0 ? order : string.CompareOrdinal(left.CandidateKey, right.CandidateKey);
    }

    private static double GetSlotAlong(LayoutLabel label, Slot slot) =>
        double.IsNaN(slot.Along) ? slot.Sign * LabelLayoutConfig.CalculateAlongOffset(slot.Step, label.Width, label.AlongPitch) : slot.Along;

    private static LabelCandidate GetOrCreate(CandidatePool pool, Slot slot, LabelPoint position)
    {
        LayoutLabel label = pool.Label;
        var key = new LabelSlotKey(slot.Side, slot.Row, slot.Step, RoundPreference((position - label.DefaultPosition).Dot(label.Along)));
        if (pool.Created != null && pool.Created.TryGetValue(key, out LabelCandidate? cached))
        {
            pool.Rank++;
            return cached;
        }

        double reach = CalculateReachFromOrigin(label, (position - label.Origin).Dot(label.Along), slot.Row);
        var spec = new CandidateGeometry(position, slot.Row, slot.Step, slot.Side, slot.Sign, pool.Preferred, reach, BuildCandidateKey(key));
        LabelCandidate candidate = CreateCandidate(label, pool.TextKey, spec) with
        {
            IsNeighborLine = slot.IsNeighborLine,
            PreferenceRank = pool.Rank++,
        };
        pool.Created?.Add(key, candidate);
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

    private static int GetDirectionPenalty(int sign, AlongDirection preferred)
    {
        if (sign == 0 || preferred is not (AlongDirection.Negative or AlongDirection.Positive))
        {
            return 0;
        }

        return (sign < 0 ? AlongDirection.Negative : AlongDirection.Positive) == preferred ? 0 : 1;
    }

    private static string BuildCandidateKey(int side, int row, int step, double alongShift) =>
        BuildCandidateKey(new LabelSlotKey(side, row, step, RoundPreference(alongShift)));

    private static string BuildCandidateKey(LabelSlotKey key) =>
        $"{key.Side}:{key.Row}:{key.Step}:{key.AlongShift.ToString("G17", CultureInfo.InvariantCulture)}";

    private static double RoundPreference(double value)
    {
        double rounded = Math.Round(value, 9);
        return rounded == 0 ? 0 : rounded;
    }

    private static LabelPoint CalculateSlotPosition(LayoutLabel label, Slot slot)
    {
        double along = GetSlotAlong(label, slot);
        return label.DefaultPosition + (label.Along * along) + (label.Normal * (slot.Side * LabelLayoutConfig.CalculateRowOffset(slot.Row, label.Height, label.RowPitch)));
    }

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
        double distance = LabelLayoutConfig.CalculateNormalizedDistance(alongShift, offset, label.AlongPitch, label.RowPitch);
        return new LabelCandidate(spec.Position, frame, label.Origin, elbow, end, moved, alongShift, spec.Row, spec.Step, spec.Side, textKey, key, DistanceFromDefault: distance, AgainstPreferred: GetDirectionPenalty(spec.Sign, spec.Preferred), Reach: spec.Reach ?? CalculateReachFromOrigin(label, (spec.Position - label.Origin).Dot(label.Along), spec.Row));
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

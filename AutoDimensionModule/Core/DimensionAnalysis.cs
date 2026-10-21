using AutoDimensionModule.Services.TextLayout;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Ось хоста грани относительно цепочки.
internal enum WitnessHost
{
    Crossing,
    Along,
    Grid,
    Other,
}

// Грань-свидетель в базисе цепочки, мм. Along — положение вдоль; PerpMin..PerpMax — протяжённость грани поперёк.
internal readonly record struct WitnessFact(double AlongMm, double PerpMinMm, double PerpMaxMm, long HostId, WitnessHost Host)
{
    internal bool CrossesLine { get; init; }
    internal bool IsCorner { get; init; }

    internal bool Spans(double perpMm)
        => PerpMinMm - DimensionThresholds.CornerJoinMm <= perpMm && perpMm <= PerpMaxMm + DimensionThresholds.CornerJoinMm;
}

// Подпись сегмента после раскладки, мм. Collisions — места, отклонённые раскладкой (препятствие или подпись).
// RejectedByObstacle / RejectedByPlaced — разбивка отказов солвера: стена/колонна против уже стоящей подписи.
internal readonly record struct LabelFact(double WidthMm, double HeightMm, bool Unresolved, int Collisions = 0)
{
    internal LabelCandidate? Placement { get; init; }
    internal int ObstacleConflicts { get; init; }
    internal int RejectedByObstacle { get; init; }
    internal int RejectedByPlaced { get; init; }

    // Расхождение фактического TextPosition с планом после Apply; 0 — совпало.
    internal double PositionMismatchMm { get; init; }
    internal bool PositionUnread { get; init; }

    internal static LabelFact FromLayout(
        LabelCandidate snapshot,
        LabelCandidate? chosen,
        bool applied,
        int collisions,
        int rejectedByObstacle = 0,
        int rejectedByPlaced = 0,
        double positionMismatchMm = 0,
        bool positionUnread = false)
    {
        LabelCandidate actual = applied && chosen is not null ? chosen : snapshot;
        return new LabelFact(
            UnitManager.FootToMm(actual.Frame.HalfWidth * 2),
            UnitManager.FootToMm(actual.Frame.HalfHeight * 2),
            !applied || chosen is null,
            collisions)
        {
            Placement = actual,
            RejectedByObstacle = rejectedByObstacle,
            RejectedByPlaced = rejectedByPlaced,
            PositionMismatchMm = positionMismatchMm,
            PositionUnread = positionUnread,
        };
    }
}

// Созданная цепочка. Базис: d = (Dx, Dy) — каноническая ось, n = (−Dy, Dx); Along = P·d, Perp = P·n, мм.
// Зазор Front — до оси стены по нормали сдвига, минимум по пробам.
// int.MaxValue — стены нет. TraceId и Score — DimLine из DIM.log; null — линию не считали.
internal sealed record ChainFact(
    long DimensionId,
    bool IsPerimeter,
    double Dx,
    double Dy,
    double PerpMm,
    IReadOnlyList<WitnessFact> Witnesses,
    IReadOnlyList<LabelFact> Labels,
    int FrontGapMm,
    string Room,
    double RoomAreaM2,
    int TraceId = 0,
    DimLineScore? Score = null)
{
    internal BoundaryWeight Weight { get; init; } = BoundaryWeight.Auxiliary;

    internal int RoomCount { get; init; } = IsPerimeter ? 0 : 1;

    internal double AlongMinMm => Witnesses.Count == 0 ? 0 : Witnesses.Min(static witness => witness.AlongMm);

    internal double AlongMaxMm => Witnesses.Count == 0 ? 0 : Witnesses.Max(static witness => witness.AlongMm);

    internal double LengthMm => AlongMaxMm - AlongMinMm;

    internal int UnresolvedCount => Labels.Count(static label => label.Unresolved);

    // Σ ширин рамок / длина цепочки. Больше 1 — текст в один ряд не помещается.
    internal double Density => LengthMm <= 0 ? 0 : Labels.Sum(static label => label.WidthMm) / LengthMm;

    internal int MaxRow => Labels.Count == 0 ? 0 : Labels.Max(static label => label.Placement?.Row ?? 0);

    internal double MaxLabelHeightMm => Labels.Count == 0 ? 0 : Labels.Max(static label => label.HeightMm);

    // Оценка поперечного запаса, нужного под фактическое число рядов: ряд × 1,5H плюс высота рамки.
    internal double RequiredGapMm => (MaxRow * 1.5 * MaxLabelHeightMm) + MaxLabelHeightMm;

    // Стена дальше, чем нужно под текст. FrontGapMm — до оси стены, поэтому дефицит консервативен.
    internal double GapShortfallMm
        => FrontGapMm == int.MaxValue ? 0 : Math.Max(0, RequiredGapMm - FrontGapMm);

    internal int RejectedByObstacle => Labels.Sum(static label => label.RejectedByObstacle);

    internal int RejectedByPlaced => Labels.Sum(static label => label.RejectedByPlaced);

    internal int PositionMismatchCount => Labels.Count(static label => label.PositionMismatchMm > 0);

    internal double MaxPositionMismatchMm => Labels.Count == 0 ? 0 : Labels.Max(static label => label.PositionMismatchMm);

    internal int PositionUnreadCount => Labels.Count(static label => label.PositionUnread);
}

internal enum DuplicateKind
{
    Full,
    Opening,
    Partial,
}

// Привязки цепочки, которые уже есть у Partner. Yields — уступает именно эта цепочка.
internal readonly record struct ChainDuplicate(long PartnerId, bool PartnerIsPerimeter, int Witnesses, DuplicateKind Kind, bool Yields);

// Почему дубль остался: отбор не увидел пару, владелец не подтвердил грань, грань защищена или не назначена.
internal enum DuplicateCause
{
    None,
    NotNeighbour,
    OwnerNotLanded,
    Protected,
    NoOwner,
}

internal readonly record struct DuplicateCauseFact(
    long PartnerId,
    bool PartnerIsPerimeter,
    DuplicateKind Kind,
    DuplicateCause Cause,
    int Witnesses,
    double PerpMm);

// Узкое место: параллельные цепочки одного помещения/направления.
internal sealed record BandFact(
    string Room,
    string Direction,
    int Chains,
    int MaxOverlap,
    int Axes,
    int SharedAxes,
    int TextChains,
    int Rows,
    int Unresolved,
    int WitnessCrossings,
    int GapShortfall,
    int MinGapMm)
{
    internal int Severity => (Unresolved * 100)
        + (TextChains * 10)
        + (SharedAxes * 5)
        + WitnessCrossings
        + GapShortfall;
}

internal sealed record ChainVerdict(
    ChainFact Chain,
    double Density,
    int RowsUsed,
    int DimensionCrossings,
    int WitnessCrossings,
    int Tight,
    IReadOnlyList<ChainDuplicate> Duplicates)
{
    // Есть совет — правило одно, в DimensionAnalysis.Advice.
    internal bool HasIssue => DimensionAnalysis.Advice(this).Count > 0;

    // Подпись перебрала не меньше HeavyCollisions мест.
    internal bool HeavyLayout => Chain.Labels.Any(static label => label.Collisions >= DimensionAnalysis.HeavyCollisions);

    // Диагностика дублей, включая пары вне AdjacentPerpMm: для проверки гипотезы о постфактум-отборе.
    internal IReadOnlyList<DuplicateCauseFact> DiagnosticDuplicates { get; init; } = [];

    internal double GapShortfallMm { get; init; }

    internal int FrameConflicts { get; init; }

    internal int LeaderConflicts { get; init; }
}

/// <summary>
/// Шаг 15 Анализ: плотность текста, дубли привязок, пересечения. Только читает факты — линии и размеры не меняет.
/// Правила — Docs/AutoDimension-Analysis.md.
/// </summary>
internal static class DimensionAnalysis
{
    // Дубль ищется только у соседей: через одну стену или в одном помещении.
    // ponytail: постоянный порог; если данные покажут ложные пары — брать зазор до стены между линиями.
    internal const double AdjacentPerpMm = 3000;

    // Раскладка тяжёлая: подпись отклонила столько мест.
    // ponytail: постоянный порог; подстроить по отчётам, если таблица счёта пустая или шумная.
    internal const int HeavyCollisions = 16;

    // sin 0,1° — допуск параллельности Revit.
    private const double ParallelSin = 0.00175;

    internal static List<ChainVerdict> Analyze(IReadOnlyList<ChainFact> chains)
    {
        double[] density = [.. chains.Select(static chain => chain.Density)];
        LedgerOwner?[][] owners = ReferenceLedger.Assign(chains);
        var verdicts = new List<ChainVerdict>(chains.Count);
        for (int i = 0; i < chains.Count; i++)
        {
            ChainFact chain = chains[i];
            int dimensionCrossings = 0;
            int witnessCrossings = 0;
            (int frameConflicts, int leaderConflicts) = TextConflicts(chain, chain);
            var duplicates = new List<ChainDuplicate>();
            var diagnostics = new List<DuplicateCauseFact>();
            for (int j = 0; j < chains.Count; j++)
            {
                if (j == i)
                {
                    continue;
                }

                ChainFact other = chains[j];
                (int otherFrames, int otherLeaders) = TextConflicts(chain, other);
                frameConflicts += otherFrames;
                leaderConflicts += otherLeaders;
                bool parallel = IsParallel(chain, other);
                witnessCrossings += WitnessCrossings(chain, other, parallel);
                if (!parallel)
                {
                    dimensionCrossings += Crosses(DimensionSegment(chain), DimensionSegment(other)) ? 1 : 0;
                    continue;
                }

                if (AlongOverlapMm(chain, other) <= DimensionThresholds.CornerJoinMm)
                {
                    continue;
                }

                if (Duplicate(chain, other) is (int count, DuplicateKind kind))
                {
                    bool neighbour = AreNeighbours(chain, other);
                    // Уступает — по тому же отбору, что до NewDimension: отдаёт other хоть одну грань.
                    bool yields = neighbour && owners[i].Any(owner => owner?.Chain == j);
                    if (neighbour)
                    {
                        duplicates.Add(new ChainDuplicate(other.DimensionId, other.IsPerimeter, count, kind, yields));
                    }

                    DuplicateCause cause = !neighbour
                        ? DuplicateCause.NotNeighbour
                        : IsProtected(chain, other)
                            ? DuplicateCause.Protected
                            : yields || owners[j].Any(owner => owner?.Chain == i)
                                ? DuplicateCause.OwnerNotLanded
                                : DuplicateCause.NoOwner;
                    diagnostics.Add(new DuplicateCauseFact(
                        other.DimensionId,
                        other.IsPerimeter,
                        kind,
                        cause,
                        count,
                        Math.Abs(chain.PerpMm - other.PerpMm)));
                }
            }

            verdicts.Add(new ChainVerdict(
                chain,
                density[i],
                chain.MaxRow,
                dimensionCrossings,
                witnessCrossings,
                frameConflicts + leaderConflicts,
                duplicates)
            {
                DiagnosticDuplicates = diagnostics,
                GapShortfallMm = chain.GapShortfallMm,
                FrameConflicts = frameConflicts,
                LeaderConflicts = leaderConflicts,
            });
        }

        return verdicts;
    }

    // Полосы для проверки гипотезы: в одном помещении и направлении видно, сколько цепочек
    // реально делят поперечное пространство, сколько осей занято и где текст уже не влезает.
    internal static List<BandFact> Bands(IReadOnlyList<ChainVerdict> verdicts)
    {
        var bands = new List<BandFact>();
        foreach (var group in verdicts.GroupBy(static verdict => (verdict.Chain.Room, DirectionOf(verdict.Chain))))
        {
            List<ChainVerdict> chains = [.. group];
            int maxOverlap = MaxOverlap(chains);
            int axes = chains.Select(static verdict => (int)Math.Round(verdict.Chain.PerpMm)).Distinct().Count();
            int sharedAxes = SharedAxes(chains);
            int minGap = chains.Min(static verdict => verdict.Chain.FrontGapMm);
            bands.Add(new BandFact(
                group.Key.Room,
                group.Key.Item2,
                chains.Count,
                maxOverlap,
                axes,
                sharedAxes,
                chains.Count(static verdict => verdict.Tight > 0),
                chains.Max(static verdict => verdict.RowsUsed),
                chains.Sum(static verdict => verdict.Chain.UnresolvedCount),
                chains.Sum(static verdict => verdict.WitnessCrossings),
                chains.Count(static verdict => verdict.GapShortfallMm > 0),
                minGap));
        }

        return [.. bands
            .OrderByDescending(static band => band.Severity)
            .ThenBy(static band => band.Room, StringComparer.Ordinal)
            .ThenBy(static band => band.Direction, StringComparer.Ordinal)];
    }

    private static string DirectionOf(ChainFact chain)
    {
        double alongX = Math.Abs(chain.Dx);
        double alongY = Math.Abs(chain.Dy);
        if (Math.Min(alongX, alongY) < 1e-6)
        {
            return alongX > alongY ? "H" : "V";
        }

        return "наклон";
    }

    // Максимум одновременно перекрывающихся интервалов; конец раньше начала на одной координате.
    private static int MaxOverlap(IReadOnlyList<ChainVerdict> chains)
    {
        var events = new List<(double At, int Delta)>(chains.Count * 2);
        foreach (ChainVerdict verdict in chains)
        {
            events.Add((verdict.Chain.AlongMinMm, 1));
            events.Add((verdict.Chain.AlongMaxMm, -1));
        }

        events.Sort(static (left, right) => left.At != right.At ? left.At.CompareTo(right.At) : left.Delta.CompareTo(right.Delta));
        int current = 0;
        int maximum = 0;
        foreach (var (_, delta) in events)
        {
            current += delta;
            maximum = Math.Max(maximum, current);
        }

        return maximum;
    }

    // Пары на одной оси: расстояние 50 мм и меньше при перекрытии вдоль.
    private static int SharedAxes(IReadOnlyList<ChainVerdict> chains)
    {
        int count = 0;
        for (int i = 0; i < chains.Count; i++)
        {
            for (int j = i + 1; j < chains.Count; j++)
            {
                ChainFact left = chains[i].Chain;
                ChainFact right = chains[j].Chain;
                if (Math.Abs(left.PerpMm - right.PerpMm) <= 50
                    && IsParallel(left, right)
                    && AlongOverlapMm(left, right) > DimensionThresholds.CornerJoinMm)
                {
                    count++;
                }
            }
        }

        return count;
    }

    // Советы по цепочке, каждый отдельно; пусто — замечаний нет.
    internal static List<string> Advice(ChainVerdict verdict)
    {
        var parts = new List<string>();
        foreach (ChainDuplicate duplicate in verdict.Duplicates.Where(static duplicate => duplicate.Yields))
        {
            parts.Add(duplicate.Kind == DuplicateKind.Full
                ? "убрать дубли: цепочка " + duplicate.PartnerId
                : "убрать привязок: " + duplicate.Witnesses + ", дубль " + duplicate.PartnerId);
        }

        if (verdict.Tight > 0)
        {
            parts.Add("пересечения текста / выносок: " + verdict.Tight);
        }

        int obstacles = verdict.Chain.Labels.Sum(static label => label.ObstacleConflicts);
        if (obstacles > 0)
        {
            parts.Add("текст × препятствие " + obstacles);
        }

        int unresolved = verdict.Chain.UnresolvedCount;
        if (unresolved > 0)
        {
            parts.Add("не разложено " + unresolved);
        }

        return parts;
    }

    // Пересечение рамок и пересечение только выносных считаются отдельно: это разные узкие места.
    private static (int Frames, int Leaders) TextConflicts(ChainFact chain, ChainFact other)
    {
        int frames = 0;
        int leaders = 0;
        for (int i = 0; i < chain.Labels.Count; i++)
        {
            if (chain.Labels[i].Placement is not { } first)
            {
                continue;
            }

            for (int j = ReferenceEquals(chain, other) ? i + 1 : 0; j < other.Labels.Count; j++)
            {
                if (other.Labels[j].Placement is not { } second || !LabelGeometry.Conflicts(first, second))
                {
                    continue;
                }

                if (first.Frame.Intersects(second.Frame))
                {
                    frames++;
                }
                else
                {
                    leaders++;
                }
            }
        }

        return (frames, leaders);
    }

    // Insulation без помещений или с меньшим их числом защищён от отдачи грани.
    private static bool IsProtected(ChainFact chain, ChainFact other)
        => chain.Weight == BoundaryWeight.Insulation && (chain.RoomCount == 0 || chain.RoomCount < other.RoomCount);

    // Кому оставить общую привязку — где тексту больше места: сначала где влезает (ρ ≤ 1), затем среднее долей
    // «ρ меньше» и «зазор до стены больше». Помещение, его площадь и назначение не важны. > 0 — оставить первой, < 0 — второй.
    internal static double KeepShare(int gapMm, double density, int otherGapMm, double otherDensity)
    {
        bool fits = density <= 1;
        if (fits != otherDensity <= 1)
        {
            return fits ? 1 : -1;
        }

        return (Share(DimLineScore.GapMm(gapMm), DimLineScore.GapMm(otherGapMm)) + Share(otherDensity, density)) / 2;
    }

    // При разном весе выигрывает больший приоритет; при равном — место для текста, затем меньший Id.
    // density — ρ цепочки, считается вызывающим один раз.
    internal static bool Weaker(ChainFact chain, double density, ChainFact other, double otherDensity)
    {
        if (chain.Weight != other.Weight)
        {
            return chain.Weight > other.Weight;
        }

        double keep = KeepShare(chain.FrontGapMm, density, other.FrontGapMm, otherDensity);
        return keep < 0 || (keep == 0 && chain.DimensionId > other.DimensionId);
    }

    // Соседи для дублей: параллельны, перекрываются вдоль, поперёк не дальше AdjacentPerpMm.
    internal static bool AreNeighbours(ChainFact chain, ChainFact other)
        => Math.Abs(chain.PerpMm - other.PerpMm) <= AdjacentPerpMm
            && IsParallel(chain, other)
            && AlongOverlapMm(chain, other) > DimensionThresholds.CornerJoinMm;

    // Общая перпендикулярная стена: грань тянется поперёк через обе линии — не дубль.
    internal static bool CrossesBoth(WitnessFact witness, ChainFact chain, ChainFact other)
        => witness.Spans(chain.PerpMm) && witness.Spans(other.PerpMm);

    internal static double Share(double value, double other)
    {
        double max = Math.Max(value, other);
        return max <= 0 ? 0 : (value - other) / max;
    }

    // Свои привязки, найденные у other: та же стена, то же положение вдоль. Пересекаемые элементы и стена через обе линии — не дубль.
    // Opening — общие только грани стен вдоль цепочки; Full — иначе все незащищённые свои есть у other.
    internal static (int Count, DuplicateKind Kind)? Duplicate(ChainFact chain, ChainFact other)
    {
        int own = 0;
        int shared = 0;
        bool opening = true;
        foreach (WitnessFact witness in chain.Witnesses)
        {
            bool sharedWitness = HasWitness(other, witness.AlongMm, witness.HostId);
            if (witness.CrossesLine || (sharedWitness && CrossesBoth(witness, chain, other)))
            {
                continue;
            }

            own++;
            if (!sharedWitness)
            {
                continue;
            }

            shared++;
            opening &= witness.Host == WitnessHost.Along;
        }

        if (shared == 0)
        {
            return null;
        }

        return (shared, opening ? DuplicateKind.Opening : shared == own ? DuplicateKind.Full : DuplicateKind.Partial);
    }

    internal static bool IsEnd(ChainFact chain, WitnessFact witness) => IsEnd(witness, chain.AlongMinMm, chain.AlongMaxMm);

    internal static bool IsEnd(WitnessFact witness, double alongMinMm, double alongMaxMm)
        => witness.AlongMm - alongMinMm <= DimensionThresholds.CornerJoinMm || alongMaxMm - witness.AlongMm <= DimensionThresholds.CornerJoinMm;

    private static bool HasWitness(ChainFact chain, double alongMm, long hostId) => WitnessIndex(chain, alongMm, hostId) >= 0;

    // Грань той же стены в том же положении вдоль; −1 — нет.
    internal static int WitnessIndex(ChainFact chain, double alongMm, long hostId)
    {
        for (int k = 0; k < chain.Witnesses.Count; k++)
        {
            WitnessFact witness = chain.Witnesses[k];
            if (witness.HostId == hostId && Math.Abs(witness.AlongMm - alongMm) <= DimensionThresholds.CornerJoinMm)
            {
                return k;
            }
        }

        return -1;
    }

    private static WitnessFact? Match(ChainFact chain, double alongMm)
    {
        foreach (WitnessFact witness in chain.Witnesses)
        {
            if (Math.Abs(witness.AlongMm - alongMm) <= DimensionThresholds.CornerJoinMm)
            {
                return witness;
            }
        }

        return null;
    }

    // Выносные линии other, которые режут размерную линию chain. Совпавшая с выносной chain не считается.
    internal static int WitnessCrossings(ChainFact chain, ChainFact other, bool parallel)
    {
        if (chain.Witnesses.Count < 2)
        {
            return 0;
        }

        ((double X, double Y) Start, (double X, double Y) End) segment = DimensionSegment(chain);
        int crossings = 0;
        foreach (WitnessFact witness in other.Witnesses)
        {
            if (parallel && Match(chain, witness.AlongMm) is not null)
            {
                continue;
            }

            double end = Math.Min(Math.Max(other.PerpMm, witness.PerpMinMm), witness.PerpMaxMm);
            if (Math.Abs(end - other.PerpMm) > DimensionThresholds.CornerJoinMm
                && Crosses(segment, (Point(other, witness.AlongMm, other.PerpMm), Point(other, witness.AlongMm, end))))
            {
                crossings++;
            }
        }

        return crossings;
    }

    internal static bool IsParallel(ChainFact chain, ChainFact other)
        => Math.Abs((chain.Dx * other.Dy) - (chain.Dy * other.Dx)) < ParallelSin;

    private static double AlongOverlapMm(ChainFact chain, ChainFact other)
        => Math.Min(chain.AlongMaxMm, other.AlongMaxMm) - Math.Max(chain.AlongMinMm, other.AlongMinMm);

    private static ((double X, double Y) Start, (double X, double Y) End) DimensionSegment(ChainFact chain)
        => (Point(chain, chain.AlongMinMm, chain.PerpMm), Point(chain, chain.AlongMaxMm, chain.PerpMm));

    private static (double X, double Y) Point(ChainFact chain, double along, double perp)
        => ((along * chain.Dx) - (perp * chain.Dy), (along * chain.Dy) + (perp * chain.Dx));

    // Пересечение внутри обоих отрезков; касание ближе CornerJoinMm не считается.
    private static bool Crosses(
        ((double X, double Y) Start, (double X, double Y) End) first,
        ((double X, double Y) Start, (double X, double Y) End) second)
    {
        double rx = first.End.X - first.Start.X;
        double ry = first.End.Y - first.Start.Y;
        double sx = second.End.X - second.Start.X;
        double sy = second.End.Y - second.Start.Y;
        double firstLength = Math.Sqrt((rx * rx) + (ry * ry));
        double secondLength = Math.Sqrt((sx * sx) + (sy * sy));
        double denominator = (rx * sy) - (ry * sx);
        if (firstLength <= DimensionThresholds.CornerJoinMm || secondLength <= DimensionThresholds.CornerJoinMm || Math.Abs(denominator) < 1e-9 * firstLength * secondLength)
        {
            return false;
        }

        double qx = second.Start.X - first.Start.X;
        double qy = second.Start.Y - first.Start.Y;
        double t = ((qx * sy) - (qy * sx)) / denominator;
        double u = ((qx * ry) - (qy * rx)) / denominator;
        double firstPad = DimensionThresholds.CornerJoinMm / firstLength;
        double secondPad = DimensionThresholds.CornerJoinMm / secondLength;
        return t > firstPad && t < 1 - firstPad && u > secondPad && u < 1 - secondPad;
    }
}

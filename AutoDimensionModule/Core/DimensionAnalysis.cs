using AutoDimensionModule.Services.TextLayout;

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
    internal bool Spans(double perpMm)
        => PerpMinMm - DimensionThresholds.CornerJoinMm <= perpMm && perpMm <= PerpMaxMm + DimensionThresholds.CornerJoinMm;
}

// Подпись сегмента после раскладки, мм. Collisions — места, отклонённые раскладкой (препятствие или подпись).
internal readonly record struct LabelFact(double WidthMm, double HeightMm, bool Unresolved, int Collisions = 0);

// Созданная цепочка. Базис: d = (Dx, Dy) — каноническая ось, n = (−Dy, Dx); Along = P·d, Perp = P·n, мм.
// Зазоры — до оси стены, минимум по пробам: Front — по нормали сдвига, Back — против, Beyond — от стены сзади до следующей.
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
    int BackGapMm,
    int BeyondGapMm,
    string Room,
    double RoomAreaM2,
    int TraceId = 0,
    DimLineScore? Score = null)
{
    internal double AlongMinMm => Witnesses.Count == 0 ? 0 : Witnesses.Min(static witness => witness.AlongMm);

    internal double AlongMaxMm => Witnesses.Count == 0 ? 0 : Witnesses.Max(static witness => witness.AlongMm);

    internal double LengthMm => AlongMaxMm - AlongMinMm;

    internal double TextHeightMm => Labels.Count == 0 ? 0 : Labels.Max(static label => label.HeightMm);

    internal int UnresolvedCount => Labels.Count(static label => label.Unresolved);

    // Σ ширин рамок / длина цепочки. Больше 1 — текст в один ряд не помещается.
    internal double Density => LengthMm <= 0 ? 0 : Labels.Sum(static label => label.WidthMm) / LengthMm;
}

internal enum DuplicateKind
{
    Full,
    Opening,
    Partial,
}

// Привязки цепочки, которые уже есть у Partner. Yields — уступает именно эта цепочка.
internal readonly record struct ChainDuplicate(long PartnerId, bool PartnerIsPerimeter, int Witnesses, DuplicateKind Kind, bool Yields);

internal sealed record ChainVerdict(
    ChainFact Chain,
    double Density,
    int RowsNeeded,
    int RowsFree,
    int RowsBeyond,
    int DimensionCrossings,
    int WitnessCrossings,
    int Tight,
    IReadOnlyList<ChainDuplicate> Duplicates)
{
    internal bool Crowded => RowsNeeded > RowsFree;

    internal bool MoveOut => Crowded && !Chain.IsPerimeter && RowsBeyond >= RowsNeeded;

    // Есть совет — правило одно, в DimensionAnalysis.Advice.
    internal bool HasIssue => DimensionAnalysis.Advice(this).Count > 0;

    // Подпись перебрала не меньше HeavyCollisions мест.
    internal bool HeavyLayout => Chain.Labels.Any(static label => label.Collisions >= DimensionAnalysis.HeavyCollisions);
}

/// <summary>
/// Шаг 15 Анализ: плотность текста, дубли привязок, пересечения. Только читает факты — линии и размеры не меняет.
/// Правила — Docs/AutoDimension-Analysis.md.
/// </summary>
internal static class DimensionAnalysis
{
    // Дубль ищется только у соседей: через одну стену или в одном помещении.
    // ponytail: постоянный порог; если данные покажут ложные пары — брать зазор до стены между линиями.
    internal const double AdjacentPerpMm = 2000;

    // Раскладка тяжёлая: подпись отклонила 1/6 предела перебора LabelLayoutConfig.MaxCandidatesPerLabel.
    // ponytail: постоянная доля; подстроить по отчётам, если таблица счёта пустая или шумная.
    internal const int HeavyCollisions = LabelLayoutConfig.MaxCandidatesPerLabel / 6;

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
            int tight = 0;
            var duplicates = new List<ChainDuplicate>();
            for (int j = 0; j < chains.Count; j++)
            {
                if (j == i)
                {
                    continue;
                }

                ChainFact other = chains[j];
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

                double height = Math.Max(chain.TextHeightMm, other.TextHeightMm);
                tight += height > 0 && Math.Abs(chain.PerpMm - other.PerpMm) < 2 * height ? 1 : 0;
                if (AreNeighbours(chain, other) && Duplicate(chain, other) is (int count, DuplicateKind kind))
                {
                    // Уступает — по тому же отбору, что до NewDimension: отдаёт other хоть одну грань.
                    bool yields = owners[i].Any(owner => owner?.Chain == j);
                    duplicates.Add(new ChainDuplicate(other.DimensionId, other.IsPerimeter, count, kind, yields));
                }
            }

            // Перед линией и за стеной место делится с цепочками напротив: берётся половина зазора.
            double textHeight = chain.TextHeightMm;
            int rowsBeyond = chain.BackGapMm == int.MaxValue ? 0 : Rows(Half(chain.BeyondGapMm), textHeight);
            verdicts.Add(new ChainVerdict(
                chain,
                density[i],
                RowsNeeded(density[i]),
                Rows(Half(chain.FrontGapMm), textHeight) + Rows(chain.BackGapMm, textHeight),
                rowsBeyond,
                dimensionCrossings,
                witnessCrossings,
                tight,
                duplicates));
        }

        return verdicts;
    }

    // Советы по цепочке, каждый отдельно; пусто — замечаний нет.
    internal static List<string> Advice(ChainVerdict verdict)
    {
        var parts = new List<string>();
        foreach (ChainDuplicate duplicate in verdict.Duplicates.Where(static duplicate => duplicate.Yields))
        {
            parts.Add(duplicate.Kind == DuplicateKind.Full
                ? "оставить габарит: дубль " + duplicate.PartnerId
                : "убрать привязок: " + duplicate.Witnesses + ", дубль " + duplicate.PartnerId);
        }

        if (verdict.MoveOut)
        {
            parts.Add("вынести за стену: рядов нужно " + verdict.RowsNeeded + ", за стеной " + verdict.RowsBeyond);
        }
        else if (verdict.Crowded)
        {
            parts.Add("тесно: рядов нужно " + verdict.RowsNeeded + ", есть " + verdict.RowsFree);
        }

        int unresolved = verdict.Chain.UnresolvedCount;
        if (unresolved > 0)
        {
            parts.Add("не разложено " + unresolved);
        }

        return parts;
    }

    // Лишние ряды сверх линии: ρ 1,2 → 1, ρ 2,5 → 2.
    internal static int RowsNeeded(double density) => density <= 1 ? 0 : (int)Math.Ceiling(density) - 1;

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

    // Уступает chain: периметр не уступает комнате (проёмы наружных стен — за ним), иначе меньший KeepShare, при равенстве — больший Id.
    // density — ρ цепочки, считается вызывающим один раз.
    internal static bool Weaker(ChainFact chain, double density, ChainFact other, double otherDensity)
    {
        if (chain.IsPerimeter != other.IsPerimeter)
        {
            return other.IsPerimeter;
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

    private static int Half(int gapMm) => gapMm == int.MaxValue ? gapMm : gapMm / 2;

    // Ряды с шагом RowPitch до оси стены. Стены нет — потолок MaxRows.
    internal static int Rows(int gapMm, double textHeightMm)
    {
        if (textHeightMm <= 0)
        {
            return 0;
        }

        if (gapMm == int.MaxValue)
        {
            return LabelLayoutConfig.MaxRows;
        }

        double pitch = textHeightMm * LabelLayoutConfig.RowPitchHeightFactor;
        int rows = (int)Math.Floor((gapMm - textHeightMm) / pitch);
        return Math.Min(LabelLayoutConfig.MaxRows, Math.Max(0, rows));
    }

    // Свои привязки, найденные у other: та же стена, то же положение вдоль. Не дубль: торец цепочки (габарит помещения остаётся у неё)
    // и общая перпендикулярная стена, чья грань проходит через обе линии.
    // Opening — общие только грани стен вдоль цепочки (проём, торец); Full — иначе все остальные свои есть у other: остаётся габарит.
    internal static (int Count, DuplicateKind Kind)? Duplicate(ChainFact chain, ChainFact other)
    {
        int own = 0;
        int shared = 0;
        bool opening = true;
        foreach (WitnessFact witness in chain.Witnesses)
        {
            bool sharedWitness = HasWitness(other, witness.AlongMm, witness.HostId);
            if (IsEnd(chain, witness) || (sharedWitness && CrossesBoth(witness, chain, other)))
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
    private static int WitnessCrossings(ChainFact chain, ChainFact other, bool parallel)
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

    private static bool IsParallel(ChainFact chain, ChainFact other)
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

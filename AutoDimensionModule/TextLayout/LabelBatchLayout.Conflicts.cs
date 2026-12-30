using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

/// <summary>Что занимает место: стены, размерные линии, уже поставленный текст.</summary>
internal static partial class LabelBatchLayout
{
    private static bool IsObstacleClear(Batch batch, int labelIndex, LabelCandidate candidate)
    {
        if (batch.ObstacleClear.TryGetValue(candidate, out bool known))
        {
            return known;
        }

        var boxes = batch.Obstacles[labelIndex];
        if (batch.Cache is { } cache && cache.TryGetObstacleClear(candidate, boxes, out bool clear))
        {
            // Попадание в стену считается и тогда, когда ответ взят из кеша.
            if (!clear)
            {
                batch.ObstacleHits++;
            }
        }
        else
        {
            clear = IsClearOfBoxes(batch, labelIndex, candidate);
            batch.Cache?.SetObstacleClear(candidate, boxes, clear);
        }

        if (clear && !IsDimensionLineClear(batch, labelIndex, candidate, out _))
        {
            clear = false;
        }

        batch.ObstacleClear[candidate] = clear;
        return clear;
    }

    private static bool IsDimensionLineClear(Batch batch, int labelIndex, LabelCandidate candidate, out int blockingChainId)
    {
        blockingChainId = -1;
        if (batch.DimensionLines is not (var lines, var index))
        {
            return true;
        }

        int? ignoredChain = LabelGeometry.SitsOnOwnLine(candidate) ? batch.Labels[labelIndex].ChainId : null;
        var search = new DimensionLineSearch(lines, candidate.Frame, ignoredChain);
        index.Visit(candidate.Box, ref search);
        bool blocked = search.FirstHit < lines.Count;
        blockingChainId = blocked ? lines[search.FirstHit].ChainId : -1;
        return !blocked;
    }

    private struct DimensionLineSearch(IReadOnlyList<ChainDimensionLine> lines, LabelQuad frame, int? ignoredChain) : PlanXyIndex.IVisitor
    {
        internal int FirstHit = lines.Count;

        public bool Visit(int id, XyBox box)
        {
            // The first input line must win regardless of the order of grid cells.
            if (id < FirstHit && lines[id].ChainId != ignoredChain && frame.Intersects(lines[id].Frame))
            {
                FirstHit = id;
            }

            return FirstHit != 0;
        }
    }

    private static bool IsBlockedOnlyByDimensionLines(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        if (IsDimensionLineClear(batch, i, candidate, out _) || !HasNeighborGap(batch, i, candidate) || FindPlacedBlocker(batch, candidate, placed) >= 0)
        {
            return false;
        }

        return IsClearOfBoxes(batch, i, candidate);
    }

    private static bool IsClearOfBoxes(Batch batch, int labelIndex, LabelCandidate candidate)
    {
        var boxes = batch.Obstacles[labelIndex];
        var search = new ObstacleClearSearch { Batch = batch, Boxes = boxes, Frame = candidate.Frame };
        // Visit возвращает false, только когда поиск остановлен первым попаданием.
        return batch.Indexes[boxes].Visit(candidate.Box, ref search);
    }

    private struct ObstacleClearSearch : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal IReadOnlyList<LabelQuad> Boxes;
        internal LabelQuad Frame;

        public bool Visit(int id, XyBox box)
        {
            if (!Boxes[id].Intersects(Frame))
            {
                return true;
            }

            Batch.ObstacleHits++;
            return false;
        }
    }

    // Свой текст цепочки мешает, а чужого на пути нет: есть смысл пробовать соседние слоты столбика.
    private static bool IsBlockedByOwnChainText(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed) =>
        IsObstacleClear(batch, i, candidate)
        && SearchPlaced(batch, candidate, placed, toleratedChain: batch.Labels[i].ChainId) is { HitTolerated: true, Blocker: < 0 };

    private static bool IsCandidateFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        return IsObstacleClear(batch, i, candidate) && FindPlacedBlocker(batch, candidate, placed) < 0;
    }

    private static bool HasNeighborGap(Batch batch, int i, LabelCandidate candidate) =>
        HasNeighborGap(batch.Labels, batch.Roles, batch.Placements, i, candidate);

    internal static bool HasNeighborGap(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelRole> roles, IReadOnlyList<LabelCandidate?> placements, int i, LabelCandidate candidate)
    {
        if (candidate.Row != 0)
        {
            return true;
        }

        double alongShift = Math.Abs(candidate.AlongShift) > LabelLayoutConfig.GeometryTolerance
            ? candidate.AlongShift
            : (candidate.Position - labels[i].DefaultPosition).Dot(labels[i].Along);
        if (Math.Abs(alongShift) <= LabelLayoutConfig.GeometryTolerance)
        {
            return true;
        }

        LabelRole role = roles[i];
        int neighborIndex = role.LineNeighborIndex(alongShift);
        if (neighborIndex < 0 || placements[neighborIndex] is not { Row: 0 } neighbor)
        {
            return true;
        }

        double direction = alongShift < 0 ? -1 : 1;
        double gap = (neighbor.Frame.Center - candidate.Frame.Center).Dot(labels[i].Along) * direction;
        return gap + LabelLayoutConfig.GeometryTolerance >= candidate.Frame.HalfWidth + neighbor.Frame.HalfWidth;
    }

    private static int FindPlacedBlocker(Batch batch, LabelCandidate candidate, PlanXyIndex placed, int ignored = -1) =>
        SearchPlaced(batch, candidate, placed, ignored).Blocker;

    private static PlacedBlockerSearch SearchPlaced(Batch batch, LabelCandidate candidate, PlanXyIndex placed, int ignored = -1, int? toleratedChain = null)
    {
        XyBox candidateEnvelope = batch.EnvelopeOf(candidate);
        XyBox reach = candidateEnvelope.Expand(LabelLayoutConfig.GeometryTolerance);
        var search = new PlacedBlockerSearch
        {
            Batch = batch,
            Candidate = candidate,
            CandidateEnvelope = candidateEnvelope,
            Reach = reach,
            Ignored = ignored,
            ToleratedChain = toleratedChain,
            Blocker = -1,
        };
        placed.Visit(reach, ref search);
        return search;
    }

    // Первая подпись, чей текст пересекает кандидата. Текст цепочки ToleratedChain поиск не останавливает, а только отмечает.
    private struct PlacedBlockerSearch : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal LabelCandidate Candidate;
        internal XyBox CandidateEnvelope;
        internal XyBox Reach;
        internal int Ignored;
        internal int? ToleratedChain;
        internal int Blocker;
        internal bool HitTolerated;

        public bool Visit(int id, XyBox occupiedEnvelope)
        {
            if (id == Ignored || !occupiedEnvelope.Intersects(Reach))
            {
                return true;
            }

            Batch.PlacedConflictChecks++;
            LabelCandidate occupied = Batch.Placements[id] ?? Batch.Defaults[id];
            if (!LabelGeometry.Conflicts(Candidate, occupied, CandidateEnvelope, occupiedEnvelope))
            {
                return true;
            }

            if (Batch.Labels[id].ChainId == ToleratedChain)
            {
                HitTolerated = true;
                return true;
            }

            Blocker = id;
            return false;
        }
    }
}

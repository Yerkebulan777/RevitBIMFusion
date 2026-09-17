namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelLayoutDiagnostics
{
    internal static LabelRejectReason UnresolvedReason(
        IReadOnlyList<IReadOnlyList<LabelCandidate>> options,
        LabelSolveStatus status,
        LabelRejectReason reported = LabelRejectReason.None)
    {
        if (reported is LabelRejectReason.TimeLimit or LabelRejectReason.NodeLimit or LabelRejectReason.CandidateLimit or LabelRejectReason.NoCandidate)
        {
            return reported;
        }

        LabelRejectReason fromStatus = LabelGroupSolver.ReasonFrom(status);
        if (fromStatus is LabelRejectReason.TimeLimit or LabelRejectReason.NodeLimit or LabelRejectReason.CandidateLimit)
        {
            return fromStatus;
        }

        bool any = false;
        for (int i = 0; i < options.Count; i++)
        {
            if (options[i].Count > 0)
            {
                any = true;
                continue;
            }

            return LabelRejectReason.ObstacleBlocked;
        }

        if (!any)
        {
            return LabelRejectReason.NoCandidate;
        }

        return ConflictKind(options);
    }

    internal static int RejectedByLabel(IReadOnlyList<LabelCandidate> pool, LabelCandidate? selected, IReadOnlyList<LabelCandidate?> neighbors, int indexInGroup)
    {
        // Компонента размещается целиком: без выбранного текста нет выбранных соседей.
        if (selected is null)
        {
            return 0;
        }

        int rejected = 0;
        for (int i = 0; i < pool.Count; i++)
        {
            LabelCandidate candidate = pool[i];
            if (candidate.CandidateKey == selected.CandidateKey)
            {
                continue;
            }

            for (int other = 0; other < neighbors.Count; other++)
            {
                if (other == indexInGroup)
                {
                    continue;
                }

                LabelCandidate? neighbor = neighbors[other];
                if (neighbor is not null && LabelGeometry.Blocks(candidate, neighbor))
                {
                    rejected++;
                    break;
                }
            }
        }

        return rejected;
    }

    internal static IReadOnlyList<LabelBox> RejectedBoxes(IReadOnlyList<LabelBox>? obstacleRejected, IReadOnlyList<LabelCandidate> pool, LabelCandidate? selected)
    {
        var boxes = new List<LabelBox>(8);
        if (obstacleRejected is not null)
        {
            for (int i = 0; i < obstacleRejected.Count && boxes.Count < 8; i++)
            {
                boxes.Add(obstacleRejected[i]);
            }
        }

        IReadOnlyList<LabelBox> nearer = RejectedNearer(pool, selected);
        for (int i = 0; i < nearer.Count && boxes.Count < 8; i++)
        {
            boxes.Add(nearer[i]);
        }

        return boxes;
    }

    private static LabelRejectReason ConflictKind(IReadOnlyList<IReadOnlyList<LabelCandidate>> options)
    {
        bool order = false;
        bool pair = false;
        for (int i = 0; i < options.Count; i++)
        {
            for (int j = i + 1; j < options.Count; j++)
            {
                for (int a = 0; a < options[i].Count; a++)
                {
                    for (int b = 0; b < options[j].Count; b++)
                    {
                        LabelCandidate left = options[i][a];
                        LabelCandidate right = options[j][b];
                        if (!LabelGeometry.Blocks(left, right))
                        {
                            continue;
                        }

                        if (LabelGeometry.ViolatesChainOrder(left, right) && !LabelGeometry.Conflicts(left, right))
                        {
                            order = true;
                        }
                        else
                        {
                            pair = true;
                        }
                    }
                }
            }
        }

        if (pair)
        {
            return LabelRejectReason.PairConflict;
        }

        return order ? LabelRejectReason.OrderConstraint : LabelRejectReason.PairConflict;
    }

    private static IReadOnlyList<LabelBox> RejectedNearer(IReadOnlyList<LabelCandidate> pool, LabelCandidate? selected)
    {
        if (pool.Count == 0)
        {
            return [];
        }

        double limit = selected?.DistanceFromDefault ?? double.MaxValue;
        var boxes = new List<LabelBox>();
        for (int i = 0; i < pool.Count && boxes.Count < 8; i++)
        {
            LabelCandidate candidate = pool[i];
            if (selected is not null && candidate.CandidateKey == selected.CandidateKey)
            {
                continue;
            }

            if (candidate.DistanceFromDefault <= limit + LabelLayoutConfig.GeometryToleranceFt)
            {
                boxes.Add(candidate.Box);
            }
        }

        return boxes;
    }
}

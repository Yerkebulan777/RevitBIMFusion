using AutoDimensionModule.Settings;

namespace AutoDimensionModule.Selection;

internal static class OppositePass
{
    internal static int[] GetScoreBands(IReadOnlyList<double> scores, Func<int, IReadOnlyList<int>> shared)
    {
        var seen = new bool[scores.Count];
        var bands = new int[scores.Count];
        for (int start = 0; start < scores.Count; start++)
        {
            if (seen[start])
            {
                continue;
            }

            var component = new List<int>();
            var pending = new Stack<int>();
            pending.Push(start);
            seen[start] = true;
            while (pending.Count > 0)
            {
                int current = pending.Pop();
                component.Add(current);
                foreach (int other in shared(current))
                {
                    if (!seen[other])
                    {
                        seen[other] = true;
                        pending.Push(other);
                    }
                }
            }

            double best = double.NaN;
            int band = -1;
            foreach (int index in component.OrderByDescending(i => scores[i]))
            {
                if (band < 0 || (scores[index] != best && best - scores[index] >= DimensionThresholds.DimLineScoreTieShare))
                {
                    best = scores[index];
                    band++;
                }

                bands[index] = band;
            }
        }

        return bands;
    }

    internal static void ResolveOpposingPairs(
        int count,
        Func<int, IReadOnlyList<int>> shared,
        Func<int, int, bool> isPair,
        Func<int, int, int> compareSiblingToLine,
        Action<int, int> takeFrom,
        bool[] drop,
        Func<int, double>? getScore = null,
        Func<int, int, bool>? canTake = null)
    {
        // Удаление лучшего по счёту не расширяет прежнюю ничью; новый счёт начинает новый выбор.
        double[]? scores = getScore is null ? null : [.. Enumerable.Range(0, count).Select(getScore)];
        int[]? bands = scores is null ? null : GetBands(scores);
        while (true)
        {
            int Compare(int first, int second)
            {
                int byBand = bands is null ? 0 : bands[first].CompareTo(bands[second]);
                return byBand != 0 ? byBand : compareSiblingToLine(first, second);
            }

            int[] order = [.. Enumerable.Range(0, count).Where(i => !drop[i])
                .OrderBy(i => i, Comparer<int>.Create(Compare))];
            bool changed = false;
            foreach (int winner in order)
            {
                foreach (int loser in shared(winner).Where(i => !drop[i])
                    .OrderBy(i => i, Comparer<int>.Create(Compare)))
                {
                    int comparison = Compare(winner, loser);
                    if (comparison >= 0 || !isPair(winner, loser)
                        || (canTake is not null && !canTake(winner, loser)))
                    {
                        continue;
                    }

                    takeFrom(winner, loser);
                    drop[loser] = true;
                    if (getScore is not null)
                    {
                        double[] currentScores = [.. Enumerable.Range(0, count).Select(getScore)];
                        if (!scores!.SequenceEqual(currentScores))
                        {
                            scores = currentScores;
                            bands = GetBands(scores);
                        }
                    }

                    changed = true;
                    break;
                }

                if (changed)
                {
                    break;
                }
            }

            if (!changed)
            {
                return;
            }
        }

        int[] GetBands(double[] currentScores) => GetScoreBands(currentScores,
            i => drop[i] ? [] : [.. shared(i).Where(other => !drop[other] && isPair(i, other))]);
    }
}

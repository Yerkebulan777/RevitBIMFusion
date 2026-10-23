namespace AutoDimensionModule.Core;

internal static class OppositePass
{
    internal static void ResolveOpposingPairs(
        int count,
        Func<int, IReadOnlyList<int>> shared,
        Func<int, int, bool> isPair,
        Func<int, int, int> compareSiblingToLine,
        Action<int, int> takeFrom,
        bool[] drop)
    {
        var judged = new HashSet<(int Left, int Right)>();
        var retry = new Queue<int>();
        for (int lineIndex = 0; lineIndex < count; lineIndex++)
        {
            ResolveLinePairs(lineIndex);
        }

        while (retry.Count > 0)
        {
            ResolveLinePairs(retry.Dequeue());
        }

        void ResolveLinePairs(int lineIndex)
        {
            while (!drop[lineIndex] && TryResolveNextPair(lineIndex))
            {
            }
        }

        bool TryResolveNextPair(int lineIndex)
        {
            foreach (int siblingIndex in shared(lineIndex))
            {
                if (drop[siblingIndex])
                {
                    continue;
                }

                if (!isPair(lineIndex, siblingIndex))
                {
                    continue;
                }

                (int left, int right) = lineIndex < siblingIndex
                    ? (lineIndex, siblingIndex)
                    : (siblingIndex, lineIndex);
                if (!judged.Add((left, right)))
                {
                    continue;
                }

                int compare = compareSiblingToLine(lineIndex, siblingIndex);
                if (compare > 0)
                {
                    takeFrom(siblingIndex, lineIndex);
                    drop[lineIndex] = true;
                    ForgetWinnerComparisons(siblingIndex);
                    if (siblingIndex < lineIndex)
                    {
                        retry.Enqueue(siblingIndex);
                    }

                    return false;
                }

                if (compare < 0)
                {
                    takeFrom(lineIndex, siblingIndex);
                    drop[siblingIndex] = true;
                    ForgetWinnerComparisons(lineIndex);
                    return true;
                }
            }

            return false;
        }

        void ForgetWinnerComparisons(int winner) => judged.RemoveWhere(pair => pair.Left == winner || pair.Right == winner);
    }
}

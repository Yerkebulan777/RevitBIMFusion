namespace AutoDimensionModule.Core;

// Один обход по индексу. Снятая линия больше не ищет. Выжившая, которая забрала Id у более поздней,
// смотрит новых соседей сразу. Если Id забрала более ранняя, она встаёт в очередь ещё раз.
internal static class OppositePass
{
    internal static void Run(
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
            Drain(lineIndex);
        }

        while (retry.Count > 0)
        {
            Drain(retry.Dequeue());
        }

        void Drain(int lineIndex)
        {
            while (!drop[lineIndex] && Step(lineIndex))
            {
            }
        }

        bool Step(int lineIndex)
        {
            foreach (int siblingIndex in shared(lineIndex))
            {
                if (drop[siblingIndex])
                {
                    continue;
                }

                (int left, int right) = lineIndex < siblingIndex
                    ? (lineIndex, siblingIndex)
                    : (siblingIndex, lineIndex);
                if (!judged.Add((left, right)) || !isPair(lineIndex, siblingIndex))
                {
                    continue;
                }

                int compare = compareSiblingToLine(lineIndex, siblingIndex);
                if (compare > 0)
                {
                    takeFrom(siblingIndex, lineIndex);
                    drop[lineIndex] = true;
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
                    return true;
                }
            }

            return false;
        }
    }
}

namespace AutoDimensionModule.Core;

// Один обход по индексу. Снятая линия больше не ищет. Выжившая после захвата смотрит соседей заново:
// счёт и вес уже другие, ничья и отказ «не пара» не остаются. Новых соседей более поздней смотрит сразу.
// Если Id забрала более ранняя, она встаёт в очередь ещё раз.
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
                    Release(siblingIndex);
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
                    Release(lineIndex);
                    return true;
                }
            }

            return false;
        }

        // Захват меняет счёт и вес. Прежняя ничья и отказ по порогу с этой линией судятся снова.
        void Release(int winner) => judged.RemoveWhere(pair => pair.Left == winner || pair.Right == winner);
    }
}

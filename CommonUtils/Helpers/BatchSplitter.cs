namespace CommonUtils.Helpers;

public static class BatchSplitter
{
    // A failed batch is halved until the bad items are alone: far fewer attempts than one by one.
    // tryApply returns null when it changed nothing. Returns the sum of the successful results.
    public static int Apply<T>(IReadOnlyList<T> items, Func<IReadOnlyList<T>, int?> tryApply, Action<T> reject)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        if (tryApply(items) is int applied)
        {
            return applied;
        }

        if (items.Count == 1)
        {
            reject(items[0]);
            return 0;
        }

        int half = items.Count / 2;

        return Apply(items.Take(half).ToList(), tryApply, reject)
            + Apply(items.Skip(half).ToList(), tryApply, reject);
    }
}

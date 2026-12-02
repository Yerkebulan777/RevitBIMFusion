namespace ClashWorksModule.Core;

internal static class ClashReviewViewSelector
{
    public const string DefaultViewName = "3D_Navisworks";
    private const string ViewNameKeyword = "Navisworks";

    public static T? Select<T>(IEnumerable<T> views, Func<T, string> getName) where T : class
    {
        T? fallback = null;
        foreach (T view in views)
        {
            string name = getName(view);
            if (string.Equals(name, DefaultViewName, StringComparison.OrdinalIgnoreCase))
            {
                return view;
            }
            if (fallback is null && name.Contains(ViewNameKeyword, StringComparison.OrdinalIgnoreCase))
            {
                fallback = view;
            }
        }
        return fallback;
    }

    public static string GetUniqueDefaultViewName(IEnumerable<string> existingNames)
    {
        var taken = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(DefaultViewName))
        {
            return DefaultViewName;
        }

        for (int suffix = 1; ; suffix++)
        {
            string candidate = $"{DefaultViewName} ({suffix})";
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}

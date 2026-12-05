namespace RevitUtils.Helpers;

public static class NavisworksViewSelector
{
    public const string ServiceViewName = "3DNavisView";
    private const string PreferredViewName = "3D_Navisworks";
    private const string ViewNameKeyword = "Navisworks";

    public static T? Select<T>(IEnumerable<T> views, Func<T, string> getName, bool matchPreferredNameExactly = false) where T : class
        => Select(views, getName, matchPreferredNameExactly, includeServiceView: false);

    public static T? SelectForExport<T>(IEnumerable<T> views, Func<T, string> getName) where T : class
        => Select(views, getName, matchPreferredNameExactly: false, includeServiceView: true);

    private static T? Select<T>(IEnumerable<T> views, Func<T, string> getName, bool matchPreferredNameExactly, bool includeServiceView) where T : class
    {
        T? otherNavisworksView = null;
        T? serviceView = null;
        foreach (T view in views)
        {
            string name = getName(view);
            bool isPreferred = matchPreferredNameExactly
                ? string.Equals(name, PreferredViewName, StringComparison.OrdinalIgnoreCase)
                : name.Contains(PreferredViewName, StringComparison.OrdinalIgnoreCase);
            if (isPreferred)
            {
                return view;
            }

            if (otherNavisworksView is null && name.Contains(ViewNameKeyword, StringComparison.OrdinalIgnoreCase))
            {
                otherNavisworksView = view;
            }

            if (includeServiceView && name == ServiceViewName)
            {
                serviceView = view;
            }
        }
        return otherNavisworksView ?? serviceView;
    }
}

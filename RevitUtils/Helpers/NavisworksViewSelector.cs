namespace RevitUtils.Helpers;

public static class NavisworksViewSelector
{
    public const string ServiceViewName = "3DNavisView";
    public const string PreferredViewName = "3D_Navisworks";
    private const string ViewNameKeyword = "Navisworks";

    /// <summary>Revit's default 3D view of one colleague in a workshared model, "{3D - user}".</summary>
    public static bool IsPersonalView(string name) => name.StartsWith("{3D -", StringComparison.Ordinal);

    /// <summary>Picks the Navisworks view or view template: the preferred name, else any name with the keyword.</summary>
    public static T? Select<T>(IEnumerable<T> views, Func<T, string> getName) where T : class
    {
        T? otherNavisworksView = null;
        foreach (T view in views)
        {
            string name = getName(view);
            if (string.Equals(name, PreferredViewName, StringComparison.OrdinalIgnoreCase))
            {
                return view;
            }

            if (otherNavisworksView is null && name.Contains(ViewNameKeyword, StringComparison.OrdinalIgnoreCase))
            {
                otherNavisworksView = view;
            }
        }
        return otherNavisworksView;
    }
}

namespace AutoDimensionModule.Ui;

internal static class DimensionCopyFilter
{
    internal static bool Matches(string name, string typeName, string? selectedType, string query) =>
        selectedType is not null && typeName == selectedType
        && name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
}

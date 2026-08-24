namespace ProjectParametersExportModule.Services;

internal static class FamilyTypeDataCategoryReader
{
    public static IReadOnlyDictionary<Guid, string> Read(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new Dictionary<Guid, string>();
        }

        var dataCategories = new Dictionary<Guid, string>();

        foreach (string line in File.ReadLines(filePath))
        {
            string[] fields = line.Split('\t');

            if (fields.Length < 5
                || !string.Equals(fields[0], "PARAM", StringComparison.Ordinal)
                || !string.Equals(fields[3], "FAMILYTYPE", StringComparison.Ordinal)
                || !Guid.TryParse(fields[1], out Guid guid)
                || string.IsNullOrWhiteSpace(fields[4]))
            {
                continue;
            }

            dataCategories[guid] = fields[4];
        }

        return dataCategories;
    }
}

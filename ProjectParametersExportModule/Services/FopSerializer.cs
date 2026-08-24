using ProjectParametersExportModule.Models;
using System.Text;

namespace ProjectParametersExportModule.Services;

internal static class FopSerializer
{
    internal static readonly Encoding FileEncoding = Encoding.Unicode;

    public static string Serialize(IReadOnlyCollection<SharedParameterDefinition> definitions)
    {
        if (definitions is null)
        {
            throw new ArgumentNullException(nameof(definitions));
        }

        IReadOnlyDictionary<string, int> groupIds = definitions
            .Select(definition => definition.GroupName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select((name, index) => (name, Id: index + 1))
            .ToDictionary(group => group.name, group => group.Id, StringComparer.Ordinal);

        var content = new StringBuilder();
        _ = content.AppendLine("# This is a Revit shared parameter file.");
        _ = content.AppendLine("# Do not edit manually.");
        _ = content.AppendLine("*META\tVERSION\tMINVERSION");
        _ = content.AppendLine("META\t2\t1");
        _ = content.AppendLine("*GROUP\tID\tNAME");

        foreach (KeyValuePair<string, int> group in groupIds.OrderBy(pair => pair.Value))
        {
            _ = content.Append("GROUP\t").Append(group.Value).Append('\t').Append(Escape(group.Key)).AppendLine();
        }

        _ = content.AppendLine("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE");

        foreach (SharedParameterDefinition definition in definitions
            .OrderBy(definition => definition.GroupName, StringComparer.Ordinal)
            .ThenBy(definition => definition.Name, StringComparer.Ordinal)
            .ThenBy(definition => definition.Guid))
        {
            _ = content.Append("PARAM\t")
                .Append(definition.Guid.ToString("D"))
                .Append('\t').Append(Escape(definition.Name))
                .Append('\t').Append(definition.DataType)
                .Append('\t').Append(definition.DataCategory)
                .Append('\t').Append(groupIds[definition.GroupName])
                .Append('\t').Append(definition.Visible ? 1 : 0)
                .Append('\t').Append(Escape(definition.Description))
                .Append('\t').Append(definition.UserModifiable ? 1 : 0)
                .Append('\t').Append(definition.HideWhenNoValue ? 1 : 0)
                .AppendLine();
        }

        return content.ToString();
    }

    private static string Escape(string value) => value
        .Replace("\r\n", " ")
        .Replace('\r', ' ')
        .Replace('\n', ' ')
        .Replace('\t', ' ');
}

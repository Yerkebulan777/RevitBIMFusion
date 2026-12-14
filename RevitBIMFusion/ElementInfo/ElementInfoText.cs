using System.Globalization;
using System.Text;

namespace ElementInfoModule.Core;

public static class ElementInfoText
{
    public static string Format(IReadOnlyList<ElementInfoRecord> elements)
    {
        if (elements.Count == 0)
        {
            return "";
        }

        var builder = new StringBuilder();
        foreach (ElementInfoRecord record in elements
                     .OrderBy(record => record.ClassName, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(record => record.Id))
        {
            builder.Append(record.ClassName).Append(" ElementId: ").Append(record.Id.ToString(CultureInfo.InvariantCulture)).AppendLine();
        }

        return builder.ToString();
    }
}

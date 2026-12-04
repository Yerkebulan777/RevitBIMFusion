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

    public static string Summary(IReadOnlyList<ElementInfoRecord> elements)
    {
        var builder = new StringBuilder();
        builder.Append("Выбрано: ").Append(elements.Count.ToString(CultureInfo.InvariantCulture));
        foreach (IGrouping<string, ElementInfoRecord> group in elements
                     .GroupBy(record => record.ClassName)
                     .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            builder.AppendLine();
            builder.Append(group.Key).Append(": ").Append(group.Count().ToString(CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}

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

        ElementInfoRecord[] ordered = elements.ToArray();
        Array.Sort(ordered, Compare);

        var builder = new StringBuilder();
        for (int i = 0; i < ordered.Length; i++)
        {
            Append(builder, ordered[i]);
            builder.AppendLine();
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

    private static int Compare(ElementInfoRecord left, ElementInfoRecord right)
    {
        int className = string.Compare(left.ClassName, right.ClassName, StringComparison.CurrentCultureIgnoreCase);
        if (className != 0)
        {
            return className;
        }

        return left.Id.CompareTo(right.Id);
    }

    private static void Append(StringBuilder builder, ElementInfoRecord record)
    {
        builder.Append(record.ClassName).Append(" ElementId: ").Append(record.Id.ToString(CultureInfo.InvariantCulture));
    }
}

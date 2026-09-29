using System.Globalization;
using System.Text;

namespace ElementInfoModule.Core;

/// <summary>
/// Текст в буфер: один элемент — одна строка.
/// Порядок: категория, тип, ElementId, параметры. Пустой слот и параметр без имени не пишутся.
/// После ElementId поля разделяет <c>; </c>.
/// </summary>
public static class ElementInfoText
{
    public static string Format(IReadOnlyList<ElementInfoRecord> elements)
    {
        if (elements.Count == 0)
        {
            return "";
        }

        var ordered = new ElementInfoRecord[elements.Count];
        for (int i = 0; i < elements.Count; i++)
        {
            ordered[i] = elements[i];
        }

        Array.Sort(ordered, Compare);

        var builder = new StringBuilder();
        for (int i = 0; i < ordered.Length; i++)
        {
            Append(builder, ordered[i]);
            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>Число элементов и число по каждой категории. Категории — в том же порядке, что сортировка текста.</summary>
    public static string Summary(IReadOnlyList<ElementInfoRecord> elements)
    {
        var counts = new Dictionary<string, int>();
        foreach (ElementInfoRecord record in elements)
        {
            counts.TryGetValue(record.Category, out int count);
            counts[record.Category] = count + 1;
        }

        var categories = new string[counts.Count];
        counts.Keys.CopyTo(categories, 0);
        Array.Sort(categories, StringComparer.CurrentCultureIgnoreCase);

        var builder = new StringBuilder();
        builder.Append("Выбрано: ").Append(elements.Count.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < categories.Length; i++)
        {
            builder.AppendLine();
            builder.Append(categories[i]).Append(": ").Append(counts[categories[i]].ToString(CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    private static int Compare(ElementInfoRecord left, ElementInfoRecord right)
    {
        int category = string.Compare(left.Category, right.Category, StringComparison.CurrentCultureIgnoreCase);
        if (category != 0)
        {
            return category;
        }

        int type = string.Compare(left.Type, right.Type, StringComparison.CurrentCultureIgnoreCase);
        if (type != 0)
        {
            return type;
        }

        int count = Math.Min(left.Parameters.Count, right.Parameters.Count);
        for (int i = 0; i < count; i++)
        {
            int value = string.Compare(left.Parameters[i].Value, right.Parameters[i].Value, StringComparison.CurrentCultureIgnoreCase);
            if (value != 0)
            {
                return value;
            }
        }

        int length = left.Parameters.Count.CompareTo(right.Parameters.Count);
        if (length != 0)
        {
            return length;
        }

        return left.Id.CompareTo(right.Id);
    }

    private static void Append(StringBuilder builder, ElementInfoRecord record)
    {
        builder.Append(record.Category);
        if (record.Type.Length > 0)
        {
            builder.Append(' ').Append(record.Type);
        }

        builder.Append(" ElementId: ").Append(record.Id.ToString(CultureInfo.InvariantCulture));

        for (int i = 0; i < record.Parameters.Count; i++)
        {
            ElementInfoParameter parameter = record.Parameters[i];
            if (parameter.Name.Length == 0 || parameter.Value.Length == 0)
            {
                continue;
            }

            builder.Append("; ").Append(parameter.Name).Append(": ").Append(parameter.Value);
        }
    }
}

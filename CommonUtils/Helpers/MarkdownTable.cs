using System.Globalization;
using System.Text;

namespace CommonUtils.Helpers;

/// <summary>Строки Markdown-таблицы. Ячейка в одну строку, «|» экранируется, числа — InvariantCulture.</summary>
public static class MarkdownTable
{
    public static void AppendHeader(StringBuilder builder, params string[] columns)
    {
        AppendRow(builder, columns);
        _ = builder.Append('|').Insert(builder.Length, "---|", columns.Length).AppendLine();
    }

    public static void AppendRow(StringBuilder builder, params object?[] cells)
        => builder.AppendLine(Row(cells));

    public static string Row(params object?[] cells)
    {
        var builder = new StringBuilder("|");
        foreach (object? cell in cells)
        {
            _ = builder.Append(' ').Append(Escape(cell)).Append(" |");
        }

        return builder.ToString();
    }

    public static string Escape(object? cell)
    {
        string text = cell is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : cell?.ToString() ?? string.Empty;
        return text.Replace("|", "\\|").Replace("\r", string.Empty).Replace("\n", " ");
    }
}

using System.IO;
using System.Text;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private static readonly HashSet<char> _invalidChars = [.. Path.GetInvalidFileNameChars()];

    public static string NormalizeLength(this string textLine, int lenght = 100)
    {
        if (!string.IsNullOrEmpty(textLine) && textLine.Length > lenght)
        {
            // Ищем последний пробел до указанной длины, чтобы оборвать на границе слова
            int spaceIndex = textLine.LastIndexOf(' ', lenght);

            textLine = spaceIndex != -1 ? $"{textLine.Substring(0, spaceIndex).Trim()}..." : $"{textLine.Substring(0, lenght).Trim()}...";
        }

        return textLine;
    }

    public static string ReplaceInvalidChars(this string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();

            StringBuilder result = new(text.Length);

            foreach (char c in text)
            {
                if (!_invalidChars.Contains(c))
                {
                    _ = result.Append(c);
                }
            }

            string output = result.ToString();

            output = output.Trim();
            output = output.TrimEnd('.');
            return output.TrimStart('0');
        }

        return string.Empty;
    }
}

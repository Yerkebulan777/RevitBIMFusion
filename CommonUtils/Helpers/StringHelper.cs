using System.Text;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private static readonly HashSet<char> _invalidChars =
    [
        '\\', '/', ':', '*', '?', '"', '<', '>', '|',
        ';', '=', '\'', ',', '{', '}', '[', ']', '~',
    ];

    /// <summary>
    /// Коэффициент текстового сходства 0..1 на основе расстояния Левенштейна.
    /// </summary>
    public static double SimilarityTo(this string a, string b)
    {
        if (string.IsNullOrEmpty(a))
        {
            throw new ArgumentException("String must not be null or empty.", nameof(a));
        }

        if (string.IsNullOrEmpty(b))
        {
            throw new ArgumentException("String must not be null or empty.", nameof(b));
        }

        a = a.ToUpperInvariant();
        b = b.ToUpperInvariant();

        int maxLen = Math.Max(a.Length, b.Length);

        return 1.0 - ((double)LevenshteinDistance(a, b) / maxLen);
    }

    // ponytail: намеренно оставлено для нечёткого поиска пользовательских имён видов Revit.
    // Пользователь может допустить опечатку; удалять только при машинном контроле имени.
    private static int LevenshteinDistance(string s, string t)
    {
        if (s.Length > t.Length)
        {
            (s, t) = (t, s);
        }

        int n = s.Length;
        int m = t.Length;

        int[] prev = new int[n + 1];
        int[] curr = new int[n + 1];

        for (int idx = 0; idx <= n; idx++)
        {
            prev[idx] = idx;
        }

        for (int jux = 1; jux <= m; jux++)
        {
            curr[0] = jux;
            char tj = t[jux - 1];

            for (int i = 1; i <= n; i++)
            {
                int cost = s[i - 1] == tj ? 0 : 1;
                curr[i] = Math.Min(Math.Min(curr[i - 1] + 1, prev[i] + 1), prev[i - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[n];
    }

    public static string NormalizeLength(this string textLine, int lengthIndex = 100)
    {
        if (!string.IsNullOrEmpty(textLine) && textLine.Length > lengthIndex)
        {
            // Ищем последний пробел до указанной длины, чтобы оборвать на границе слова
            int spaceIndex = textLine.LastIndexOf(' ', lengthIndex);

            textLine = spaceIndex != -1 ? $"{textLine.Substring(0, spaceIndex)}..." : $"{textLine.Substring(0, lengthIndex)}...";
        }

        return textLine;
    }

    public static string ReplaceInvalidChars(this string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        StringBuilder sb = new(text.Length);

        foreach (char c in text.Where(c => !_invalidChars.Contains(c)))
        {
            _ = sb.Append(c);
        }

        // ponytail: срез Span исключает две лишние строки от цепочки Trim.
        ReadOnlySpan<char> result = sb.ToString()
            .AsSpan()
            .Trim()
            .TrimEnd('.');

        return result.ToString();
    }


}

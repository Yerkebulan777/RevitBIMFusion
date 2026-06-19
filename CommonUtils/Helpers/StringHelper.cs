using System.IO;
using System.Text;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private static readonly HashSet<char> _invalidChars = [.. Path.GetInvalidFileNameChars()];

    /// <summary>
    /// Возвращает элемент с максимальным текстовым сходством к <paramref name="text"/>,
    /// если оно не меньше <paramref name="factor"/>; иначе default(T).
    /// </summary>
    public static T? FuzzyFirstOrDefault<T>(this IEnumerable<T> source, Func<T, string> selector, string text, double factor = 0.5)
    {
        T? best = default;
        double bestScore = factor;

        foreach (T item in source)
        {
            double score = selector(item).SimilarityTo(text);

            if (score >= bestScore)
            {
                bestScore = score;
                best = item;
            }
        }

        return best;
    }

    /// <summary>
    /// Коэффициент текстового сходства 0..1 на основе расстояния Левенштейна.
    /// </summary>
    public static double SimilarityTo(this string a, string b, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b))
        {
            return 1.0;
        }

        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return 0.0;
        }

        if (comparison is StringComparison.OrdinalIgnoreCase or StringComparison.InvariantCultureIgnoreCase or StringComparison.CurrentCultureIgnoreCase)
        {
            a = a.ToUpperInvariant();
            b = b.ToUpperInvariant();
        }

        int maxLen = Math.Max(a.Length, b.Length);

        return 1.0 - (double)LevenshteinDistance(a, b) / maxLen;
    }

    // Левенштейн с двумя строками вместо полной матрицы — O(n*m) время, O(min(n,m)) память.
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

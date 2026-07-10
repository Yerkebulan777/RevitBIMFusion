namespace CommonUtils.Helpers;

public static class StringHelper
{
    private static readonly HashSet<char> _invalidFileNameChars = new(Path.GetInvalidFileNameChars());

    /// <summary>Сходство строк 0..1 по Левенштейну.</summary>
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
            int spaceIndex = textLine.LastIndexOf(' ', lengthIndex);

            textLine = spaceIndex != -1 ? $"{textLine[..spaceIndex]}..." : $"{textLine[..lengthIndex]}...";
        }

        return textLine;
    }

    /// <summary>Универсальный санитайзер имени файла: удаляет недопустимые символы
    /// (<see cref="Path.GetInvalidFileNameChars"/>), обрезает пробелы и завершающие точки.
    /// При <paramref name="asciiOnly"/> дополнительно отбрасывает не-ASCII (нужно для
    /// temp-файлов виртуального принтера, где кириллица рассогласуется с именем драйвера).
    /// Пустой результат возвращает <paramref name="fallback"/>.</summary>
    public static string GetSafeFileName(this string text, bool asciiOnly = false, string fallback = "")
    {
        fallback ??= string.Empty;

        if (string.IsNullOrEmpty(text))
        {
            return fallback;
        }

        char[] buffer = new char[text.Length];
        int written = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (_invalidFileNameChars.Contains(c))
            {
                continue;
            }

            if (asciiOnly && c >= 128)
            {
                continue;
            }

            buffer[written++] = c;
        }

        ReadOnlySpan<char> result = buffer.AsSpan(0, written).Trim().TrimEnd('.');

        return result.Length == 0 ? fallback : result.ToString();
    }
}

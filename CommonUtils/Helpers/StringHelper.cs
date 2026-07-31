namespace CommonUtils.Helpers;

public static class StringHelper
{
    private static readonly HashSet<char> _invalidFileNameChars = [.. Path.GetInvalidFileNameChars()];


    public static string GetSafeFileName(this string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Text must not be null or empty.");
        }

        int written = 0;

        char[] buffer = new char[text.Length];

        for (int idx = 0; idx < text.Length; idx++)
        {
            char c = text[idx];

            if (_invalidFileNameChars.Contains(c))
            {
                continue;
            }

            buffer[written++] = c;
        }

        ReadOnlySpan<char> result = buffer.AsSpan(0, written).Trim().TrimEnd('.');

        return NormalizeLength(result.ToString());

    }


    public static string NormalizeLength(this string textLine, int lengthIndex = 100)
    {
        if (!string.IsNullOrEmpty(textLine) && textLine.Length > lengthIndex)
        {
            int spaceIndex = textLine.LastIndexOf(' ', lengthIndex);

            if (spaceIndex > lengthIndex / 2)
            {
                textLine = $"{textLine[..spaceIndex]}...";
            }
        }

        return textLine;
    }


}

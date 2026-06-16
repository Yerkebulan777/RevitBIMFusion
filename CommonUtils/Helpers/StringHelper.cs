using System.IO;
using System.Text;

namespace CommonUtils.Helpers
{
    public static class StringHelper
    {
        private static readonly HashSet<char> InvalidChars = new(Path.GetInvalidFileNameChars());

        public static string NormalizeLength(this string textLine, int lenght = 100)
        {
            if (!string.IsNullOrEmpty(textLine) && textLine.Length > lenght)
            {
                // Ищем последний пробел до указанной длины, чтобы оборвать на границе слова
                int spaceIndex = textLine.LastIndexOf(' ', lenght);

                if (spaceIndex != -1)
                    textLine = $"{textLine.Substring(0, spaceIndex).Trim()}...";
                else
                    textLine = $"{textLine.Substring(0, lenght).Trim()}...";
            }

            return textLine;
        }

        public static string ReplaceInvalidChars(this string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                text = text.Trim();

                StringBuilder result = new(text.Length);

                foreach (char c in text)
                {
                    if (!InvalidChars.Contains(c))
                    {
                        _ = result.Append(c);
                    }
                }

                return result.ToString();
            }

            return string.Empty;
        }
    }
}

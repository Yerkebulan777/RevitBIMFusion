using System.Diagnostics;
using System.IO;
using System.Text;

namespace CommonUtils.Helpers
{
    public static class StringHelper
    {
        private static readonly HashSet<char> InvalidChars = new HashSet<char>(Path.GetInvalidFileNameChars());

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

        public static string NormalizeLength(this string textLine, int lenght = 100)
        {
            if (!string.IsNullOrEmpty(textLine) && textLine.Length > lenght)
            {
                int emptyIndex = textLine.LastIndexOf(string.Empty, lenght);

                if (emptyIndex != -1)
                {
                    textLine = $"{textLine.Substring(0, emptyIndex).Trim()}...";
                }
            }

            return textLine;
        }

        public static void CopyToClipboard(this string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                try
                {
                    TextCopy.ClipboardService.SetText(text);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Ошибка при копировании в буфер обмена: {ex.Message}");
                }
            }
        }

    }
}

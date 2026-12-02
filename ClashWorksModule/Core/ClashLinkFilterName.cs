using System.Text;

namespace ClashWorksModule.Core;

internal static class ClashLinkFilterName
{
    private const string BaseName = "RevitBIMFusion - ClashWorks Link";
    private static readonly char[] _forbiddenChars = ['\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~'];

    public static string Build(string? username)
    {
        string trimmed = username?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return BaseName;
        }

        var builder = new StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (!char.IsControl(c) && Array.IndexOf(_forbiddenChars, c) < 0)
            {
                _ = builder.Append(c);
            }
        }

        string sanitized = builder.ToString().Trim();
        return sanitized.Length == 0 ? BaseName : $"{BaseName} ({sanitized})";
    }
}

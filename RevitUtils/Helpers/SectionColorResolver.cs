namespace RevitUtils.Helpers;

public static class SectionColorResolver
{
    private const string ProjectFolderName = "01_PROJECT";

    private static readonly string[] _colorEnabledSuffixes = ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];
    private static readonly string[] _colorDisabledSuffixes = ["KJ", "KR", "KG"];

    public static bool IsColorEnabled(string inputPath)
    {
        return TryGetSectionBounds(inputPath, out int sectionStart, out int sectionLength)
            && TryResolveSuffix(inputPath, sectionStart, sectionLength, out bool isColorEnabled)
            && isColorEnabled;
    }

    private static bool TryGetSectionBounds(string inputPath, out int sectionStart, out int sectionLength)
    {
        sectionStart = 0;
        sectionLength = 0;

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return false;
        }

        int projectStart = FindSegmentStart(inputPath, ProjectFolderName);
        if (projectStart < 0)
        {
            return false;
        }

        sectionStart = projectStart + ProjectFolderName.Length;
        while (sectionStart < inputPath.Length && IsSeparator(inputPath[sectionStart]))
        {
            sectionStart++;
        }

        if (sectionStart == inputPath.Length)
        {
            return false;
        }

        int sectionEnd = sectionStart;
        while (sectionEnd < inputPath.Length && !IsSeparator(inputPath[sectionEnd]))
        {
            sectionEnd++;
        }

        sectionLength = sectionEnd - sectionStart;
        return true;
    }

    private static int FindSegmentStart(string path, string segment)
    {
        int index = 0;

        while (index < path.Length)
        {
            int found = path.IndexOf(segment, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return -1;
            }

            int before = found - 1;
            int after = found + segment.Length;

            if ((found == 0 || IsSeparator(path[before]))
                && (after == path.Length || IsSeparator(path[after])))
            {
                return found;
            }

            index = found + segment.Length;
        }

        return -1;
    }

    private static bool TryResolveSuffix(string path, int sectionStart, int sectionLength, out bool isColorEnabled)
    {
        foreach (string suffix in _colorEnabledSuffixes)
        {
            if (EndsWithSuffix(path, sectionStart, sectionLength, suffix))
            {
                isColorEnabled = true;
                return true;
            }
        }

        foreach (string suffix in _colorDisabledSuffixes)
        {
            if (EndsWithSuffix(path, sectionStart, sectionLength, suffix))
            {
                isColorEnabled = false;
                return true;
            }
        }

        isColorEnabled = false;
        return false;
    }

    private static bool EndsWithSuffix(string path, int sectionStart, int sectionLength, string suffix)
    {
        if (sectionLength < suffix.Length)
        {
            return false;
        }

        int suffixStart = sectionStart + sectionLength - suffix.Length;

        return string.Compare(path, suffixStart, suffix, 0, suffix.Length, StringComparison.OrdinalIgnoreCase) == 0;
    }

    private static bool IsSeparator(char c) => c == '\\' || c == '/';
}

using System.Text;

namespace CommonUtils.Helpers;

public static class SectionColorResolver
{
    private static readonly HashSet<string> _colorEnabledCodes = new(StringComparer.Ordinal)
    {
        "AR", "AS", "APT", "АР", "АС", "АПТ",
        "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK",
        "ОВ", "ВК", "ЭОМ", "ЭМ", "ПС", "СС", "ОВИК",
    };

    private static readonly HashSet<string> _colorDisabledCodes = new(StringComparer.Ordinal)
    {
        "KJ", "KR", "KG", "КЖ", "КР", "КГ",
    };

    private static readonly string[] _knownCodes = _colorEnabledCodes
        .Concat(_colorDisabledCodes)
        .OrderByDescending(code => code.Length)
        .ToArray();

    public static bool IsColorEnabled(IEnumerable<string?> sectionNames)
    {
        if (sectionNames == null)
        {
            throw new ArgumentNullException(nameof(sectionNames));
        }

        List<string?> names = sectionNames.ToList();

        for (int index = names.Count - 1; index >= 0; index--)
        {
            if (TryResolve(names[index], out bool isColorEnabled))
            {
                return isColorEnabled;
            }
        }

        return false;
    }

    private static bool TryResolve(string? sectionName, out bool isColorEnabled)
    {
        isColorEnabled = false;

        if (sectionName == null || sectionName.Trim().Length == 0)
        {
            return false;
        }

        foreach (string token in GetTokens(sectionName))
        {
            if (TryResolveToken(token, out isColorEnabled))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> GetTokens(string sectionName)
    {
        StringBuilder token = new(sectionName.Length);

        foreach (char c in sectionName)
        {
            if (char.IsLetterOrDigit(c))
            {
                _ = token.Append(char.ToUpperInvariant(c));
                continue;
            }

            if (token.Length > 0)
            {
                yield return token.ToString();
                _ = token.Clear();
            }
        }

        if (token.Length > 0)
        {
            yield return token.ToString();
        }
    }

    private static bool TryResolveToken(string token, out bool isColorEnabled)
    {
        string candidate = TrimLeadingDigits(token);

        foreach (string code in _knownCodes)
        {
            if (candidate == code || IsCodeWithNumericSuffix(candidate, code))
            {
                isColorEnabled = _colorEnabledCodes.Contains(code);
                return true;
            }
        }

        isColorEnabled = false;
        return false;
    }

    private static string TrimLeadingDigits(string token)
    {
        int index = 0;

        while (index < token.Length && char.IsDigit(token[index]))
        {
            index++;
        }

        return index == 0 ? token : token.Substring(index);
    }

    private static bool IsCodeWithNumericSuffix(string token, string code)
    {
        return token.Length > code.Length
            && token.StartsWith(code, StringComparison.Ordinal)
            && char.IsDigit(token[code.Length]);
    }
}

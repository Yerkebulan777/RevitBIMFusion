using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal sealed record ClashOpeningSymbolContext(string? PreferredName, ClashOpeningServiceKind ServiceKind, string? ModelName, string? SystemName);

internal static class ClashOpeningSymbolSelector
{
    private const string LeftBoundary = @"(?<![\p{L}\p{Nd}])";
    private const string RightBoundary = @"(?![\p{L}\p{Nd}])";

    private static readonly Regex _ductPattern = BuildPattern(["ОВ", "OV", "HVAC"], ["ВЕНТ", "ВОЗДУХ"]);
    private static readonly Regex _hvacPipePattern = BuildPattern(["ОВ", "OV"], ["ОТОП", "ТЕПЛ"]);
    private static readonly Regex _hvacMarkerPattern = BuildPattern(["ОВ", "OV", "Т1", "Т2", "T1", "T2"], ["ОТОП", "ТЕПЛ"]);
    private static readonly Regex _plumbingPipePattern = BuildPattern(["ВК", "VK"], ["ВОД", "КАН", "ТРУБ"]);
    private static readonly Regex _trayPattern = BuildPattern(["ЭОМ", "ЭО", "СС", "EOM", "SS"], ["ЛОТ", "ЭЛЕКТР"]);
    private static readonly Regex _modelDisciplinePattern = BuildPattern(["ОВ", "ВК", "ЭОМ", "СС", "ТХ", "АР", "КР"], []);

    public static string? Select(IReadOnlyList<string> symbolNames, ClashOpeningSymbolContext context)
    {
        if (symbolNames.Count == 0)
        {
            return null;
        }
        if (symbolNames.Count == 1)
        {
            return symbolNames[0];
        }

        if (!string.IsNullOrWhiteSpace(context.PreferredName))
        {
            string? preferred = symbolNames.FirstOrDefault(name => string.Equals(name, context.PreferredName, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        (Regex primary, Regex? secondary) = GetPriorityPatterns(context);
        HashSet<string>? modelTokens = string.IsNullOrWhiteSpace(context.ModelName)
            ? null
            : ReadModelDisciplineTokens(context.ModelName!);

        int bestScore = 0;
        string? bestName = null;

        foreach (string name in symbolNames)
        {
            int score = primary.IsMatch(name) ? 4 : secondary is not null && secondary.IsMatch(name) ? 2 : 0;
            if (modelTokens is not null && HasMatchingToken(name, modelTokens))
            {
                score += 3;
            }

            if (bestName is null || score > bestScore
                || (score == bestScore && StringComparer.CurrentCultureIgnoreCase.Compare(name, bestName) < 0))
            {
                bestScore = score;
                bestName = name;
            }
        }

        return bestName;
    }

    private static HashSet<string>? ReadModelDisciplineTokens(string modelName)
    {
        MatchCollection matches = _modelDisciplinePattern.Matches(modelName);
        if (matches.Count == 0)
        {
            return null;
        }

        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in matches)
        {
            _ = tokens.Add(match.Value);
        }
        return tokens;
    }

    private static bool HasMatchingToken(string name, HashSet<string> modelTokens)
    {
        foreach (Match match in _modelDisciplinePattern.Matches(name))
        {
            if (modelTokens.Contains(match.Value))
            {
                return true;
            }
        }
        return false;
    }

    private static (Regex Primary, Regex? Secondary) GetPriorityPatterns(ClashOpeningSymbolContext context) => context.ServiceKind switch
    {
        ClashOpeningServiceKind.Duct or ClashOpeningServiceKind.Equipment => (_ductPattern, null),
        ClashOpeningServiceKind.Tray => (_trayPattern, null),
        _ => IsHeatingPipe(context.SystemName) || IsHeatingPipe(context.ModelName)
            ? (_hvacPipePattern, _plumbingPipePattern)
            : (_plumbingPipePattern, _hvacPipePattern),
    };

    private static bool IsHeatingPipe(string? text) =>
        !string.IsNullOrWhiteSpace(text) && _hvacMarkerPattern.IsMatch(text);

    private static Regex BuildPattern(string[] exact, string[] prefix)
    {
        IEnumerable<string> parts = exact.Select(token => $"{LeftBoundary}{Regex.Escape(token)}{RightBoundary}")
            .Concat(prefix.Select(token => $"{LeftBoundary}{Regex.Escape(token)}"));
        return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }
}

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
        string[] modelTokens = string.IsNullOrWhiteSpace(context.ModelName)
            ? []
            : _modelDisciplinePattern.Matches(context.ModelName).Cast<Match>().Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        string[] tokenPatterns = [.. modelTokens.Select(token => $"{LeftBoundary}{Regex.Escape(token)}{RightBoundary}")];

        int bestScore = 0;
        string? bestName = null;

        foreach (string name in symbolNames)
        {
            int score = primary.IsMatch(name) ? 4 : secondary is not null && secondary.IsMatch(name) ? 2 : 0;
            if (tokenPatterns.Any(pattern => Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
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

    private static (Regex Primary, Regex? Secondary) GetPriorityPatterns(ClashOpeningSymbolContext context) => context.ServiceKind switch
    {
        ClashOpeningServiceKind.Duct => (_ductPattern, null),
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

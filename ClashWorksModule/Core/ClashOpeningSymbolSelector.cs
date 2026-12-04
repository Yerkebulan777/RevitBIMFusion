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

        int bestScore = 0;
        string? bestName = null;
        bool tied = false;

        foreach (string name in symbolNames)
        {
            int score = primary.IsMatch(name) ? 4 : secondary is not null && secondary.IsMatch(name) ? 2 : 0;
            if (modelTokens.Any(token => Regex.IsMatch(name, $"{LeftBoundary}{Regex.Escape(token)}{RightBoundary}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            {
                score += 3;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestName = name;
                tied = false;
            }
            else if (score == bestScore && score > 0)
            {
                tied = true;
            }
        }

        return bestScore > 0 && !tied
            ? bestName
            : symbolNames.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).First();
    }

    /// <summary>
    /// The type of a task that was found in the model rather than placed: it keeps its own type, unless the saved choice for
    /// this host kind exists in its family. A task ClashWorks placed follows <see cref="Select"/> instead.
    /// </summary>
    public static string KeepOrPreferred(string currentName, string? preferredName, IReadOnlyList<string> candidateNames)
    {
        if (string.IsNullOrWhiteSpace(preferredName))
        {
            return currentName;
        }

        string? preferred = candidateNames.FirstOrDefault(name => string.Equals(name, preferredName, StringComparison.OrdinalIgnoreCase));
        return preferred ?? currentName;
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

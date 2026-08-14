using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AutoDimensionModule.Tests;

/// <summary>
/// Строки логов, процитированные в доках (`Docs/AutoDimension-*.md`, в обратных кавычках),
/// обязаны соответствовать формат-строкам в коде — защита от рассинхрона документации.
///
/// Док может сокращать строку лога многоточием «…» (любой фрагмент, включая пустой) и называть
/// плейсхолдеры как угодно (`{N}`, `{Count}`, `{GapMm}` вместо `{GapMm:F0}`), но литеральные
/// фрагменты обязаны совпадать с формат-строкой кода по порядку. Если в коде переименовали или
/// удалили строку лога, а доки не обновили — тест падает с указанием файла и фрагмента.
/// </summary>
public class DocsLogConsistencyTests
{
    // Префиксы, по которым backtick-фрагмент в доках опознаётся как ссылка на строку лога:
    // все логи AutoDimension начинаются с одного из них. Пути (`%USERPROFILE%\…`) исключаются
    // отдельно (содержат обратную косую черту).
    private static readonly string[] LogPrefixes =
    [
        "периметр:", "flood:", "flood-подозрение:", "контур:",
        "room-boundaries:", "отсев линий:", "room-линии:", "debug-линии:", "debug-стили:",
        "IFC closed", "IFC open", "IFC no contour", "IFC gaps:",
        "RB включено", "merge:", "Per-room pipeline:", "room-group:", "room-corners:", "room-drop:", "RoomSide",
        "== Итог:", "=== AutoDimension:", "знак нормали", "без id",
        "коротких по весу",
    ];

    private static readonly string[] DocFiles =
    [
        "AutoDimension.md",
        "AutoDimension-Perimeter.md",
        "AutoDimension-Rooms.md",
    ];

    // Первый строковый литерал вызова Log(Information|Warning|Debug|Error) — формат-строка
    // (для LogWarning(ex, "...") первый литерал тоже сообщение). «\??» — null-conditional «?.»:
    // logger?.LogX либо logger.LogX. $-интерполяция не матчится.
    private static readonly Regex LogCallRegex = new(
        @"logger\??\.Log(?:Information|Warning|Debug|Error|Critical)\(\s*(?:[^""]*?,\s*)?(""[^""\\]*(?:\\.[^""\\]*)*"")",
        RegexOptions.Compiled);

    private static readonly Regex BacktickRegex = new("`([^`]+)`", RegexOptions.Compiled);

    private static readonly string RepoRoot = FindRepoRoot();

    [Fact]
    public void LogStringsInDocsMatchCodeFormatStrings()
    {
        var snippets = CollectDocLogSnippets().ToList();
        HashSet<string> templates = CollectLogTemplates();
        List<string> failures = [];

        foreach ((string doc, string snippet) in snippets)
        {
            Regex pattern = ToPattern(snippet);

            if (!templates.Any(pattern.IsMatch))
            {
                failures.Add($"  {doc}: `{snippet}`");
            }
        }

        Assert.True(
            failures.Count == 0,
            "Строки логов из Docs/AutoDimension-*.md не найдены в формат-строках кода:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, failures)
            + Environment.NewLine
            + $"Формат-строк в коде найдено: {templates.Count}.");
    }

    [Fact]
    public void RoomMergeLogReportsOnlyStageLineCounts()
    {
        const string expected = "\"merge: {InsideRooms} after local merge → {Groups} after cross-room merge\"";

        Assert.Contains(expected, CollectLogTemplates());
    }

    // Формат-строки логов модуля и RevitUtils (RoomSide / debug-линии живут там).
    private static HashSet<string> CollectLogTemplates()
    {
        var templates = new HashSet<string>(StringComparer.Ordinal);
        string[] roots =
        [
            Path.Combine(RepoRoot, "AutoDimensionModule"),
            Path.Combine(RepoRoot, "RevitUtils"),
        ];

        foreach (string root in roots)
        {
            foreach (string file in Directory
                         .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                         .Where(static file => !IsBuildArtifact(file)))
            {
                string text = File.ReadAllText(file);

                foreach (Match match in LogCallRegex.Matches(text))
                {
                    _ = templates.Add(match.Groups[1].Value);
                }
            }
        }

        return templates;
    }

    private static bool IsBuildArtifact(string path) =>
        path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    // Backtick-пары собираются построчно и вне ```-блоков (mermaid): сплошной поиск по файлу
    // сбивает пары на тройных обратных кавычках fence'а — финальная пара строки остаётся без
    // партнёра (именно из-за этого тест пропускал фрагменты в конце файла).
    private static IEnumerable<(string Doc, string Snippet)> CollectDocLogSnippets()
    {
        foreach (string doc in DocFiles)
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot, "Docs", doc));
            bool inFence = false;

            foreach (string line in text.Split('\n'))
            {
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    continue;
                }

                if (inFence)
                {
                    continue;
                }

                foreach (Match match in BacktickRegex.Matches(line))
                {
                    string snippet = match.Groups[1].Value.Trim();

                    if (IsLogReference(snippet))
                    {
                        yield return (doc, snippet);
                    }
                }
            }
        }
    }

    private static bool IsLogReference(string snippet) =>
        !snippet.Contains('\\')
        && LogPrefixes.Any(prefix => snippet.StartsWith(prefix, StringComparison.Ordinal));

    // «…» → любой фрагмент (включая пустой); {…} → любой плейсхолдер формат-строки (имя и формат
    // не важны, напр. {GapMm} совпадает с {GapMm:F0}); остальное — литералы в порядке следования.
    private static Regex ToPattern(string snippet)
    {
        var builder = new StringBuilder();

        for (int index = 0; index < snippet.Length; index++)
        {
            char c = snippet[index];

            if (c == '…')
            {
                _ = builder.Append(".*");
            }
            else if (c == '{')
            {
                _ = builder.Append(@"\{[^{}\n]*\}");
                int close = snippet.IndexOf('}', index);
                index = close >= 0 ? close : index;
            }
            else
            {
                _ = builder.Append(Regex.Escape(c.ToString()));
            }
        }

        return new Regex(builder.ToString(), RegexOptions.Compiled);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);

        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RevitBIMFusion.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            "Корень репозитория (RevitBIMFusion.sln) не найден от " + AppContext.BaseDirectory);
    }
}

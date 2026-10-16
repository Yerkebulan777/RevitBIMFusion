using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoDimensionModule.Core;

// Один md на все .rvt: сверху инструкция по всем файлам и сводка, ниже секция «файл — вид» (заменяется при повторном Run).
// Каждая секция начинается с инструкции «Что исправить»; таблицы — только цепочки и помещения с замечаниями.
internal static class DimensionAnalysisReport
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimensionAnalysis.md");

    private const string Title = "# Анализ авторазмеров";

    private const string Legend = """
        <details><summary>Обозначения</summary>

        - Секция — «файл — вид»; повторный Run её заменяет. [A]…[D] — шаги в Docs/AutoDimension-Analysis.md.
        - ρ — Σ ширин адаптированных рамок / длина цепочки; больше 1 означает превышение суммарной ширины над длиной, а не отказ солвера.
        - Линия — #TraceId в DIM.log. Шаг пл. — шаг плотности, мм: наименьшее по рядам размеров подряд среднее / n; меньше CriticalDensityStepMm — плотная, размеров нет — ∞.
        - Счёт — DimLineScore, счёт одной линии: Σ и коэффициенты 0…1. В DIM.log: Зазор g, Площ. a, Центр c, Плотн. d, Элем. k. Счёт пары склейки (Rooms Proportion Unique Overlap Shift Length Proximity OwnWall DensityRows TextMargin Collinearity SharedFaces WallBetween MergeCoefficient) — только в DIM.log.
        - Элем. — стены и колонны, которые режет линия: 1 при ≤ 1, 0 при ≥ 10.
        - Коллизии — места, отклонённые раскладкой подписи: всего / макс на подпись.
        - Ряд солвера — максимальный фактически применённый ряд (0 — линия); занятость и пересечения — по адаптированным рамкам и правилам солвера. Неприменённая компонента проверяется в штатных позициях.

        </details>
        """;

    private const int MaxExamples = 3;

    private static readonly string[] ScoreColumns =
        ["Размер", "Линия", "Помещение", "Шаг пл.", "Σ", "Зазор", "Площ.", "Центр", "Плотн.", "Элем.", "Коллизии"];

    // Выравнивание колонок: L — текст влево, R — числа вправо.
    private const string SummaryAlign = "LLRRRRRRRRRRRR";
    // Три текстовые колонки (размер, линия, помещение), остальные — числа.
    private static readonly string ScoreAlign = "LLL" + new string('R', ScoreColumns.Length - 3);

    // Порядок = колонки сводки после «Файл — вид» и «Прогон». Сумма по строкам — инструкция по всем файлам.
    private enum Metric
    {
        Chains,
        Labels,
        Over,
        Unresolved,
        Opening,
        Full,
        Partial,
        WitnessCrossings,
        DimensionCrossings,
        Tight,
        Incomplete,
        Obstacles,
    }

    private static readonly string[] SummaryColumns =
    [
        "Файл — вид", "Прогон", "Цепочек", "Подписей", "ρ > 1", "Не разложено", "Дубли проём", "Дубли полн", "Дубли част",
        "× выносная", "× размер", "Цепочек с пересечениями текста / выносок", "Неприменённых цепочек", "Текст × препятствие",
    ];

    private static readonly Regex CellSeparator = new(@"(?<!\\)\|", RegexOptions.CultureInvariant);

    internal static bool TryWrite(string path, string heading, int viewScale, IReadOnlyList<ChainVerdict> verdicts, ILogger logger)
    {
        try
        {
            MarkdownDocument report = MarkdownDocument.Load(path);
            Upsert(report, heading, DateTime.Now, viewScale, verdicts);
            report.Save(path);
            return true;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            logger.LogWarning(ex, "Отчёт анализа не записан: {Path}", path);
            return false;
        }
    }

    internal static void Upsert(MarkdownDocument document, string heading, DateTime runAt, int viewScale, IReadOnlyList<ChainVerdict> verdicts)
    {
        int[] counts = Count(verdicts);
        document.SetSection(heading, Section(runAt, viewScale, verdicts, counts));

        var cells = new List<object?> { heading, runAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
        cells.AddRange(counts.Cast<object?>());
        document.Preamble = Preamble(SummaryRows(document.Preamble, heading, MarkdownTable.Row([.. cells])));
    }

    private static string Preamble(List<string> rows)
    {
        int[] total = new int[SummaryColumns.Length - 2];
        foreach (string row in rows)
        {
            string[] cells = CellSeparator.Split(row.Trim().Trim('|'));
            for (int i = 0; i < total.Length && i + 2 < cells.Length; i++)
            {
                total[i] += int.TryParse(cells[i + 2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
            }
        }

        var builder = new StringBuilder();
        // Сводка — первая таблица преамбулы: SummaryRows читает её строки.
        _ = builder.AppendLine(Title).AppendLine();
        _ = builder.AppendLine("**Сводка — файлов и видов: " + rows.Count + "**").AppendLine();
        AppendHeader(builder, SummaryAlign, SummaryColumns);
        foreach (string row in rows)
        {
            _ = builder.AppendLine(row);
        }

        _ = builder.AppendLine().AppendLine("**Что исправить — все файлы и виды**").AppendLine();
        AppendInstructions(builder, total, examples: null);
        _ = builder.AppendLine().Append(Legend);
        return builder.ToString();
    }

    // Строки сводки других секций остаются; своя заменяется по первой ячейке.
    private static List<string> SummaryRows(string preamble, string heading, string row)
    {
        List<string> rows = [.. preamble.Split('\n')
            .Select(static line => line.TrimEnd('\r'))
            .SkipWhile(static line => !line.StartsWith("|", StringComparison.Ordinal))
            .TakeWhile(static line => line.StartsWith("|", StringComparison.Ordinal))
            .Skip(2)];
        // Старые три эвристики не являются результатами солвера; до нового Run их нельзя суммировать.
        if (preamble.Contains("| Рядов мало |"))
        {
            for (int i = 0; i < rows.Count; i++)
            {
                string[] cells = CellSeparator.Split(rows[i].Trim().Trim('|'));
                rows[i] = "|" + string.Join("|", cells.Take(cells.Length - 3)) + "| — | — | — |";
            }
        }

        string key = MarkdownTable.Row(heading);
        int index = rows.FindIndex(line => line.StartsWith(key, StringComparison.Ordinal));
        if (index >= 0)
        {
            rows[index] = row;
        }
        else
        {
            rows.Add(row);
        }

        return rows;
    }

    private static string Section(DateTime runAt, int viewScale, IReadOnlyList<ChainVerdict> verdicts, int[] counts)
    {
        double[] density = [.. verdicts.Select(static verdict => verdict.Density).OrderBy(static value => value)];
        var builder = new StringBuilder();
        _ = builder.AppendLine("**Прогон** " + runAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            + " · масштаб 1:" + viewScale
            + " · цепочек " + verdicts.Count + " (периметр " + verdicts.Count(static verdict => verdict.Chain.IsPerimeter) + ")"
            + " · подписей " + counts[(int)Metric.Labels]
            + " · ρ медиана " + Ratio(Percentile(density, 0.5)) + ", p90 " + Ratio(Percentile(density, 0.9))
            + ", макс " + Ratio(density.Length == 0 ? 0 : density[^1]));
        _ = builder.AppendLine();
        _ = builder.AppendLine("### Что исправить");
        _ = builder.AppendLine();
        AppendInstructions(builder, counts, predicate => Examples(verdicts, predicate));

        // Критично: текст не встал ни в одно место. Остальные проблемные — в «Счёт проблемных линий»; цепочка — в одной из двух.
        AppendScores(builder, "Критично: текст не разложен", verdicts.Where(static verdict => verdict.Chain.UnresolvedCount > 0));

        List<ChainVerdict> flagged = [.. verdicts
            .Where(static verdict => verdict.HasIssue)
            .OrderByDescending(static verdict => verdict.Density)];
        if (flagged.Count > 0)
        {
            _ = builder.AppendLine();
            _ = builder.AppendLine("### Цепочки с замечаниями");
            _ = builder.AppendLine();
            AppendHeader(
                builder,
                "LLRRRRRLL",
                "Размер", "Помещение", "S, м²", "L, мм", "ρ", "Ряд солвера: макс.", "× выносная", "Дубли", "Совет");
            foreach (ChainVerdict verdict in flagged)
            {
                ChainFact chain = verdict.Chain;
                MarkdownTable.AppendRow(
                    builder,
                    chain.DimensionId,
                    chain.Room,
                    chain.RoomAreaM2.ToString("0.#", CultureInfo.InvariantCulture),
                    Math.Round(chain.LengthMm),
                    Ratio(verdict.Density),
                    verdict.RowsUsed,
                    verdict.WitnessCrossings,
                    Lines(verdict.Duplicates.Select(Duplicate)),
                    Lines(DimensionAnalysis.Advice(verdict)));
            }
        }

        AppendScores(
            builder,
            "Счёт проблемных линий",
            verdicts.Where(static verdict => verdict.Chain.UnresolvedCount == 0 && (verdict.HasIssue || verdict.HeavyLayout)));
        AppendCrowdedRooms(builder, verdicts);
        return builder.ToString();
    }

    // DimLineScore по коэффициентам — для сверки с DIM.log по #TraceId.
    private static void AppendScores(StringBuilder builder, string heading, IEnumerable<ChainVerdict> verdicts)
    {
        ChainFact[] chains = [.. verdicts.Select(static verdict => verdict.Chain).OrderBy(static chain => chain.DimensionId)];
        if (chains.Length == 0)
        {
            return;
        }

        _ = builder.AppendLine();
        _ = builder.AppendLine("### " + heading);
        _ = builder.AppendLine();
        AppendHeader(builder, ScoreAlign, ScoreColumns);
        foreach (ChainFact chain in chains)
        {
            string[] score = chain.Score is DimLineScore known
                ? [DimensionReferenceDensity.FormatMm(known.DensityStepMm), .. new[] { known.Total, known.Gap, known.Area, known.Center, known.Density, known.Collision }.Select(Ratio)]
                : [.. Enumerable.Repeat("—", ScoreColumns.Length - 4)];
            MarkdownTable.AppendRow(builder, [chain.DimensionId, Line(chain), chain.Room, .. score, Collisions(chain)]);
        }
    }

    private static string Line(ChainFact chain) => chain.TraceId == 0 ? "—" : "#" + chain.TraceId;

    // Пункт на строку ячейки; пусто — «—».
    private static string Lines(IEnumerable<string> items)
    {
        string text = string.Join("<br>", items);
        return text.Length == 0 ? "—" : text;
    }

    // Заголовок таблицы с выравниванием: align — по букве на колонку, R — вправо.
    private static void AppendHeader(StringBuilder builder, string align, params string[] columns)
    {
        if (align.Length != columns.Length)
        {
            throw new ArgumentException("Выравнивание: " + align.Length + " букв на " + columns.Length + " колонок.", nameof(align));
        }

        MarkdownTable.AppendRow(builder, columns);
        _ = builder.AppendLine("|" + string.Concat(align.Select(static side => side == 'R' ? "---:|" : "---|")));
    }

    private static string Collisions(ChainFact chain)
        => chain.Labels.Count == 0 ? "—" : chain.Labels.Sum(static label => label.Collisions) + " / " + chain.Labels.Max(static label => label.Collisions);

    // Порядок — по влиянию на чертёж. Как исправить — только в инструкции по всем файлам; в секции — ссылка и примеры.
    private static void AppendInstructions(StringBuilder builder, int[] counts, Func<Func<ChainVerdict, bool>, string>? examples)
    {
        int Of(Metric metric) => counts[(int)metric];
        (int Count, string Problem, string Fix, string Reference, Func<ChainVerdict, bool> Chains)[] items =
        [
            (Of(Metric.Opening) + Of(Metric.Full) + Of(Metric.Partial),
                "Дубли привязок: " + (Of(Metric.Opening) + Of(Metric.Full) + Of(Metric.Partial))
                    + " (проём " + Of(Metric.Opening) + ", полных " + Of(Metric.Full) + ", частичных " + Of(Metric.Partial) + ")",
                "остались после отбора граней (`ReferenceLedger`): владелец не принял грань в `NewDimension` — смотреть `ledger` в DIM.log; "
                    + "пересекаемый элемент сохраняет свои грани; Insulation без помещений или с меньшим их числом защищён; "
                    + "внутренняя грань выигрывает у крайней, затем приоритет веса, при равном весе — место для текста (ρ, зазор)",
                "[A]",
                static verdict => verdict.Duplicates.Any(static duplicate => duplicate.Yields)),
            (Of(Metric.Unresolved),
                "Текст не разложен: " + Of(Metric.Unresolved),
                "смотреть отказы реализованного солвера в DIM.log и рамки занятой зоны на 16 DIM Analysis",
                "[B] [C.3]",
                static verdict => verdict.Chain.UnresolvedCount > 0),
            (Of(Metric.Obstacles),
                "Текст пересекает препятствие: " + Of(Metric.Obstacles),
                "проверить адаптированную рамку и препятствие, отклонившее позиции солвера",
                "[C.2]",
                static verdict => verdict.Chain.Labels.Any(static label => label.ObstacleConflicts > 0)),
            (Of(Metric.WitnessCrossings),
                "Выносные режут размерные линии: " + Of(Metric.WitnessCrossings),
                "в полосе короткая цепочка ближе к стене, длинная дальше; треки — алгоритм левого края",
                "[C.2]",
                static verdict => verdict.WitnessCrossings > 0),
            (Of(Metric.Tight),
                "Цепочек с пересечениями текста / выносок: " + Of(Metric.Tight),
                "проверить итоговые рамки и выноски по правилам LabelGeometry.Conflicts",
                "[C.2]",
                static verdict => verdict.Tight > 0),
            (Of(Metric.DimensionCrossings),
                "Размерные линии пересекаются: " + Of(Metric.DimensionCrossings),
                "проверить концы после 09 Дотягивание концов (заход за ось стены) и порядок треков",
                "[C.2]",
                static verdict => verdict.DimensionCrossings > 0),
        ];

        int number = 0;
        foreach ((int count, string problem, string fix, string reference, Func<ChainVerdict, bool> chains) in items)
        {
            if (count <= 0)
            {
                continue;
            }

            number++;
            _ = examples is null
                ? builder.AppendLine(number + ". **" + problem + "** " + reference).AppendLine("   - Как: " + fix + ".")
                : builder.AppendLine(number + ". **" + problem + "** → " + reference + "." + examples(chains));
        }

        if (number == 0)
        {
            _ = builder.AppendLine("Замечаний нет.");
        }
    }

    private static void AppendCrowdedRooms(StringBuilder builder, IReadOnlyList<ChainVerdict> verdicts)
    {
        var rooms = verdicts
            .Select(static verdict => verdict.Chain)
            .Where(static chain => !chain.IsPerimeter)
            .GroupBy(static chain => chain.Room)
            .Select(static room => new
            {
                Name = room.Key,
                Area = room.First().RoomAreaM2,
                Chains = room.Count(),
                Density = Share(room.Sum(static chain => chain.Labels.Sum(static label => label.WidthMm)), room.Sum(static chain => chain.LengthMm)),
            })
            .Where(static room => room.Density > 1)
            .OrderBy(static room => room.Area)
            .ToList();
        if (rooms.Count == 0)
        {
            return;
        }

        _ = builder.AppendLine();
        _ = builder.AppendLine("### Помещения с ρ > 1");
        _ = builder.AppendLine();
        AppendHeader(builder, "LRRR", "Помещение", "S, м²", "Цепочек", "ρ");
        foreach (var room in rooms)
        {
            MarkdownTable.AppendRow(builder, room.Name, room.Area.ToString("0.#", CultureInfo.InvariantCulture), room.Chains, Ratio(room.Density));
        }
    }

    // Размер × размер считается у обеих цепочек; конфликты текста — число затронутых цепочек.
    private static int[] Count(IReadOnlyList<ChainVerdict> verdicts)
    {
        ChainDuplicate[] yielded = [.. verdicts.SelectMany(static verdict => verdict.Duplicates).Where(static duplicate => duplicate.Yields)];
        LabelFact[] labels = [.. verdicts.SelectMany(static verdict => verdict.Chain.Labels)];
        int[] counts = new int[SummaryColumns.Length - 2];
        counts[(int)Metric.Chains] = verdicts.Count;
        counts[(int)Metric.Labels] = labels.Length;
        counts[(int)Metric.Over] = verdicts.Count(static verdict => verdict.Density > 1);
        counts[(int)Metric.Unresolved] = verdicts.Sum(static verdict => verdict.Chain.UnresolvedCount);
        counts[(int)Metric.Opening] = yielded.Count(static duplicate => duplicate.Kind == DuplicateKind.Opening);
        counts[(int)Metric.Full] = yielded.Count(static duplicate => duplicate.Kind == DuplicateKind.Full);
        counts[(int)Metric.Partial] = yielded.Count(static duplicate => duplicate.Kind == DuplicateKind.Partial);
        counts[(int)Metric.WitnessCrossings] = verdicts.Sum(static verdict => verdict.WitnessCrossings);
        counts[(int)Metric.DimensionCrossings] = verdicts.Sum(static verdict => verdict.DimensionCrossings) / 2;
        counts[(int)Metric.Tight] = verdicts.Count(static verdict => verdict.Tight > 0);
        counts[(int)Metric.Incomplete] = verdicts.Count(static verdict => verdict.Chain.UnresolvedCount > 0);
        counts[(int)Metric.Obstacles] = labels.Sum(static label => label.ObstacleConflicts);
        return counts;
    }

    private static string Examples(IReadOnlyList<ChainVerdict> verdicts, Func<ChainVerdict, bool> predicate)
    {
        long[] ids = [.. verdicts.Where(predicate).OrderByDescending(static verdict => verdict.Density).Take(MaxExamples).Select(static verdict => verdict.Chain.DimensionId)];
        return ids.Length == 0 ? string.Empty : " Размеры: " + string.Join(", ", ids) + ".";
    }

    private static string Duplicate(ChainDuplicate duplicate)
    {
        string kind = duplicate.Kind switch
        {
            DuplicateKind.Full => "полный",
            DuplicateKind.Opening => "проём",
            _ => "част.",
        };
        return (duplicate.PartnerIsPerimeter ? "П " : string.Empty) + duplicate.PartnerId + " " + kind + "×" + duplicate.Witnesses + (duplicate.Yields ? " ↓" : string.Empty);
    }

    private static double Share(double part, double whole) => whole <= 0 ? 0 : part / whole;

    private static string Ratio(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    // Ближайший ранг по отсортированному массиву.
    private static double Percentile(double[] sorted, double share)
        => sorted.Length == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(share * sorted.Length) - 1)];
}

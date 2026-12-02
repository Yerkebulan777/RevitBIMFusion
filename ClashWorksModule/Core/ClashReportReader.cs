using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal static class ClashReportReader
{
    private sealed class ReadDiagnostics
    {
        public Encoding Encoding { get; set; } = Encoding.UTF8;
        public Encoding? DeclaredEncoding { get; set; }
        public int TotalTables { get; set; }
        public int MainTables { get; set; }
        public int TablesWithoutHeader { get; set; }
        public int TablesWithoutIdColumns { get; set; }
        public int DataRows { get; set; }
        public int RowsWithoutName { get; set; }
        public int RowsWithoutRevitId { get; set; }
        public int MissingImages { get; set; }
        public string? SampleHeaders { get; set; }
        public string? SampleUnmatchedId { get; set; }
        public string? SampleMissingImage { get; set; }
        public HashSet<string> UnknownStatuses { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly record struct PendingIssue(ClashIssue Issue, string? MissingImage, string? UnknownStatus);

    private const int MaxSampleLength = 80;

    private static readonly Regex _elementId = new(
        @"(?:Element ID|ID объекта|Идентификатор элемента|ИД элемента|Код элемента)\s*:\s*(?<id>[0-9]+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ClashTest> Read(string path, ILogger? logger = null)
    {
        var diagnostics = new ReadDiagnostics();
        HtmlDocument html = LoadDocument(path, diagnostics);
        string reportDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var tests = new List<ClashTest>();
        string testName = Path.GetFileNameWithoutExtension(path);

        foreach (HtmlNode table in html.DocumentNode.Descendants("table"))
        {
            diagnostics.TotalTables++;
            if (table.HasClass("testSummaryTable"))
            {
                HtmlNode? nameCell = table.Descendants("td").FirstOrDefault(cell => cell.HasClass("testName"));
                string name = ReadText(nameCell);
                testName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name;
            }
            else if (table.HasClass("mainTable"))
            {
                diagnostics.MainTables++;
                var issues = ReadRows(table, reportDirectory, diagnostics);
                if (issues.Count > 0)
                {
                    tests.Add(new ClashTest(testName, issues));
                }
            }
        }

        LogReadSummary(path, logger, tests, diagnostics);
        return tests;
    }

    private static HtmlDocument LoadDocument(string path, ReadDiagnostics diagnostics)
    {
        using FileStream stream = File.OpenRead(path);
        bool hasBom = HasBom(stream);
        stream.Position = 0;

        var html = new HtmlDocument { OptionEnableBreakLineForInnerText = true };
        html.Load(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        diagnostics.DeclaredEncoding = html.DeclaredEncoding;

        if (!hasBom && diagnostics.DeclaredEncoding is not null && html.StreamEncoding is not null
            && diagnostics.DeclaredEncoding.CodePage != html.StreamEncoding.CodePage)
        {
            var reloaded = new HtmlDocument { OptionEnableBreakLineForInnerText = true };
            if (stream.CanSeek)
            {
                stream.Position = 0;
                reloaded.Load(stream, diagnostics.DeclaredEncoding, detectEncodingFromByteOrderMarks: false);
            }
            else
            {
                reloaded.Load(path, diagnostics.DeclaredEncoding, detectEncodingFromByteOrderMarks: false);
            }
            diagnostics.Encoding = reloaded.StreamEncoding ?? diagnostics.DeclaredEncoding;
            return reloaded;
        }

        diagnostics.Encoding = html.StreamEncoding ?? Encoding.UTF8;
        return html;
    }

    private static bool HasBom(Stream stream)
    {
        byte[] bom = new byte[4];
        int read = stream.Read(bom, 0, bom.Length);
        if (read >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
        {
            return true;
        }
        if (read >= 2 && ((bom[0] == 0xFF && bom[1] == 0xFE) || (bom[0] == 0xFE && bom[1] == 0xFF)))
        {
            return true;
        }
        return read >= 4 && bom[0] == 0x00 && bom[1] == 0x00 && bom[2] == 0xFE && bom[3] == 0xFF;
    }

    private static void LogReadSummary(string path, ILogger? logger, IReadOnlyList<ClashTest> tests, ReadDiagnostics diagnostics)
    {
        if (logger is null)
        {
            return;
        }

        int totalIssues = tests.Sum(test => test.Issues.Count);
        int skippedRows = diagnostics.RowsWithoutName + diagnostics.RowsWithoutRevitId;
        string encodingName = diagnostics.Encoding.WebName;
        string declaredName = diagnostics.DeclaredEncoding?.WebName ?? "none";

        if (tests.Count == 0)
        {
            logger.LogWarning(
                "No clashes recognized in {Path} (encoding={Encoding}, declared={DeclaredEncoding}, tables={TotalTables}, mainTables={MainTables}, noHeader={NoHeader}, noIdCols={NoIdCols}, dataRows={DataRows}, noName={NoName}, noRevitId={NoRevitId}, sampleHeaders={SampleHeaders}, sampleId={SampleId})",
                path,
                encodingName,
                declaredName,
                diagnostics.TotalTables,
                diagnostics.MainTables,
                diagnostics.TablesWithoutHeader,
                diagnostics.TablesWithoutIdColumns,
                diagnostics.DataRows,
                diagnostics.RowsWithoutName,
                diagnostics.RowsWithoutRevitId,
                diagnostics.SampleHeaders ?? "none",
                diagnostics.SampleUnmatchedId ?? "none");
            return;
        }

        logger.LogInformation(
            "Loaded clash report {Path} (encoding={Encoding}): tests={Tests}, issues={Issues}, skippedRows={SkippedRows}",
            path, encodingName, tests.Count, totalIssues, skippedRows);

        if (skippedRows > 0 || diagnostics.MissingImages > 0 || diagnostics.UnknownStatuses.Count > 0
            || diagnostics.TablesWithoutHeader > 0 || diagnostics.TablesWithoutIdColumns > 0)
        {
            string unknownStatuses = diagnostics.UnknownStatuses.Count == 0
                ? "none"
                : string.Join(", ", diagnostics.UnknownStatuses);
            logger.LogWarning(
                "Clash report {Path} warnings: noHeader={NoHeader}, noIdCols={NoIdCols}, skippedRows={SkippedRows} (noName={NoName}, noRevitId={NoRevitId}, sampleId={SampleId}), missingImages={MissingImages} (sample={SampleImage}), unknownStatuses={UnknownStatuses}",
                path,
                diagnostics.TablesWithoutHeader,
                diagnostics.TablesWithoutIdColumns,
                skippedRows,
                diagnostics.RowsWithoutName,
                diagnostics.RowsWithoutRevitId,
                diagnostics.SampleUnmatchedId ?? "none",
                diagnostics.MissingImages,
                diagnostics.SampleMissingImage ?? "none",
                unknownStatuses);
        }
    }

    private static List<ClashIssue> ReadRows(HtmlNode table, string reportDirectory, ReadDiagnostics diagnostics)
    {
        var issues = new List<ClashIssue>();
        int nameColumn = -1;
        int statusColumn = -1;
        int groupColumn = -1;
        int commentColumn = -1;
        int columnsAfterComment = 0;
        int[] idColumns = [-1, -1];
        int[] pathColumns = [-1, -1];
        int[] itemNameColumns = [-1, -1];
        int[] itemStarts = [-1, -1];
        string groupName = "";
        string groupComment = "";
        PendingIssue? groupWithoutChildren = null;
        bool foundHeader = false;
        string? sampleHeaders = null;
        int sampleHeaderColumns = 0;

        foreach (HtmlNode row in table.SelectNodes("./tr|./thead/tr|./tbody/tr") ?? Enumerable.Empty<HtmlNode>())
        {
            HtmlNodeCollection? cells = row.SelectNodes("./td|./th");
            if (cells is null)
            {
                continue;
            }

            if (nameColumn < 0 || row.HasClass("headerRow"))
            {
                string[] headers = cells.Select(NormalizeHeader).ToArray();
                int headerNameColumn = Array.FindIndex(headers, header => header is
                    "clash name" or "наименование конфликта" or "имя конфликта" or "имя коллизии");
                if (headerNameColumn >= 0)
                {
                    foundHeader = true;
                    nameColumn = headerNameColumn;
                    statusColumn = Array.FindIndex(headers, header => header is "status" or "статус");
                    groupColumn = Array.FindIndex(headers, header => header is "clash group" or "группа конфликтов");
                    commentColumn = Array.FindIndex(headers, header => header is "comments" or "комментарии");
                    columnsAfterComment = cells.Count - commentColumn - 1;
                    idColumns = FindItemColumns(cells, headers, header => header is "item id" or "идентификатор элемента" or "id объекта");
                    pathColumns = FindItemColumns(cells, headers, header => header is "path" or "item path" or "путь");
                    itemNameColumns = FindItemColumns(cells, headers, header => header is
                        "item name" or "элемент имя" or "имя элемента" or "наименование элемента" or "имя объекта" or "имя");
                    HtmlNode[] headerCells = cells.ToArray();
                    itemStarts[0] = Array.FindIndex(headerCells, cell => cell.HasClass("item1Header"));
                    itemStarts[1] = Array.FindIndex(headerCells, cell => cell.HasClass("item2Header"));
                    if (idColumns[0] < 0 && idColumns[1] < 0)
                    {
                        sampleHeaders = string.Join(" | ", headers.Take(12));
                    }
                }
                else if (!foundHeader && headers.Length > Math.Max(1, sampleHeaderColumns))
                {
                    sampleHeaderColumns = headers.Length;
                    sampleHeaders = string.Join(" | ", headers.Take(8));
                }

                continue;
            }

            bool isChild = row.HasClass("childRow") || row.HasClass("childRowLast");
            if (groupWithoutChildren is { } pendingGroup && !isChild)
            {
                CommitIssue(pendingGroup);
                groupWithoutChildren = null;
            }

            // Navisworks leaves out item cells when an object or its quick properties are absent.
            bool standardRow = cells[0].HasClass("contentCell") || cells[0].HasClass("clashGroupCell");
            int actualCommentColumn = standardRow && commentColumn >= 0
                ? cells.Count - columnsAfterComment - 1
                : commentColumn;
            string name = GetCellText(cells, nameColumn);
            string comment = GetCellText(cells, actualCommentColumn);
            int item1Start = standardRow ? itemStarts[0] : -1;
            int item2Start = standardRow ? itemStarts[1] : -1;
            HtmlNode[]? item1Cells = GetItemCells(cells, item1Start, itemNumber: 1);
            HtmlNode[]? item2Cells = GetItemCells(cells, item2Start, itemNumber: 2);
            ClashElement? first = ReadElement(cells, item1Cells, idColumns[0], pathColumns[0], item1Start);
            ClashElement? second = ReadElement(cells, item2Cells, idColumns[1], pathColumns[1], item2Start);
            string firstElementName = ReadItemName(cells, item1Cells, itemNameColumns[0], item1Start);
            string secondElementName = ReadItemName(cells, item2Cells, itemNameColumns[1], item2Start);
            if (row.HasClass("clashGroupRow"))
            {
                groupName = name;
                groupComment = comment;
                if (name.Length > 0 && (first is not null || second is not null))
                {
                    groupWithoutChildren = CreateIssue("");
                }
                continue;
            }

            diagnostics.DataRows++;
            if (name.Length == 0)
            {
                diagnostics.RowsWithoutName++;
                continue;
            }
            if (first is null && second is null)
            {
                diagnostics.RowsWithoutRevitId++;
                diagnostics.SampleUnmatchedId ??= ReadUnmatchedIdSample(cells, idColumns, itemStarts, standardRow);
                continue;
            }

            string group = GetCellText(cells, groupColumn);
            if (isChild)
            {
                groupWithoutChildren = null;
                if (group.Length == 0)
                {
                    group = groupName;
                }
                if (groupComment.Length > 0)
                {
                    comment = comment.Length == 0 ? groupComment : groupComment + "\n\n" + comment;
                }
            }

            CommitIssue(CreateIssue(group));

            PendingIssue CreateIssue(string issueGroup)
            {
                string source = row.SelectSingleNode(".//img")?.GetAttributeValue("src", "") ?? "";
                string? imagePath = ReadImagePath(reportDirectory, source);
                string? missingImage = imagePath is null && !string.IsNullOrWhiteSpace(source) ? source.Trim() : null;

                string statusText = GetCellText(cells, statusColumn);
                ClashStatus status = ReadStatus(statusText);
                string? unknownStatus = status == ClashStatus.Unknown && statusText.Length > 0 ? statusText : null;

                var issue = new ClashIssue(name, issueGroup, status, comment, first, second, imagePath, firstElementName, secondElementName);
                return new PendingIssue(issue, missingImage, unknownStatus);
            }
        }

        if (!foundHeader)
        {
            diagnostics.TablesWithoutHeader++;
            diagnostics.SampleHeaders ??= sampleHeaders;
        }
        else if (idColumns[0] < 0 && idColumns[1] < 0)
        {
            diagnostics.TablesWithoutIdColumns++;
            diagnostics.SampleHeaders ??= sampleHeaders;
        }

        if (groupWithoutChildren is { } trailingGroup)
        {
            CommitIssue(trailingGroup);
        }
        return issues;

        void CommitIssue(PendingIssue pending)
        {
            if (pending.MissingImage is not null)
            {
                diagnostics.MissingImages++;
                diagnostics.SampleMissingImage ??= pending.MissingImage;
            }
            if (pending.UnknownStatus is not null && diagnostics.UnknownStatuses.Count < 5)
            {
                _ = diagnostics.UnknownStatuses.Add(pending.UnknownStatus);
            }
            issues.Add(pending.Issue);
        }
    }

    private static string? ReadUnmatchedIdSample(HtmlNodeCollection cells, int[] idColumns, int[] itemStarts, bool standardRow)
    {
        for (int item = 0; item < idColumns.Length; item++)
        {
            if (idColumns[item] < 0)
            {
                continue;
            }

            int itemStart = standardRow ? itemStarts[item] : -1;
            HtmlNode[]? itemCells = GetItemCells(cells, itemStart, itemNumber: item + 1);
            string raw = ReadItemCell(cells, itemCells, idColumns[item], itemStart);
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string[] tokens = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string normalized = string.Join(" ", tokens);
            string sample = normalized.Length > MaxSampleLength ? normalized[..MaxSampleLength] : normalized;
            return sample;
        }

        return null;
    }

    private static int[] FindItemColumns(HtmlNodeCollection cells, string[] headers, Func<string, bool> matches)
    {
        int[] columns = [-1, -1];
        var unlabelled = new Queue<int>();
        for (int index = 0; index < headers.Length; index++)
        {
            if (!matches(headers[index]))
            {
                continue;
            }

            HtmlNode cell = cells[index];
            if (cell.HasClass("generalHeader"))
            {
                continue;
            }

            int item;
            if (cell.HasClass("item1Header"))
            {
                item = 0;
            }
            else if (cell.HasClass("item2Header"))
            {
                item = 1;
            }
            else
            {
                unlabelled.Enqueue(index);
                continue;
            }

            if (columns[item] < 0)
            {
                columns[item] = index;
            }
        }

        for (int item = 0; item < columns.Length && unlabelled.Count > 0; item++)
        {
            if (columns[item] < 0)
            {
                columns[item] = unlabelled.Dequeue();
            }
        }
        return columns;
    }

    private static ClashElement? ReadElement(HtmlNodeCollection cells, HtmlNode[]? itemCells, int idColumn, int pathColumn, int itemStart)
    {
        if (idColumn < 0)
        {
            return null;
        }

        string text = ReadItemCell(cells, itemCells, idColumn, itemStart);
        Match match = _elementId.Match(text);
        if (!match.Success || !long.TryParse(match.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id == 0)
        {
            return null;
        }

        string path = pathColumn >= 0 ? ReadItemCell(cells, itemCells, pathColumn, itemStart) : "";
        string? model = null;
        string? revitPath = null;
        foreach (string node in path.Split('>'))
        {
            string file = node.Trim();
            string? name = GetExportModelName(file);
            if (name is null)
            {
                continue;
            }
            bool isRevit = file.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase);
            model = isRevit || file.EndsWith(".nwc", StringComparison.OrdinalIgnoreCase) ? name : null;
            revitPath = isRevit && Path.IsPathRooted(file) ? file : null;
        }

        return new ClashElement(id, model, revitPath, HasUnrecognizedPath: path.Length > 0 && model is null);
    }

    private static string ReadItemName(HtmlNodeCollection cells, HtmlNode[]? itemCells, int nameColumn, int itemStart) =>
        nameColumn < 0 ? "" : ReadItemCell(cells, itemCells, nameColumn, itemStart);

    private static string NormalizeHeader(HtmlNode cell) =>
        string.Join(" ", ReadText(cell).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static HtmlNode[]? GetItemCells(HtmlNodeCollection cells, int itemStart, int itemNumber)
    {
        if (itemStart < 0)
        {
            return null;
        }

        string itemClass = $"item{itemNumber}Content";
        string russianItemClass = $"элемент{itemNumber}Содержимое";
        return cells.Where(cell => cell.HasClass(itemClass) || cell.HasClass(russianItemClass)).ToArray();
    }

    private static string ReadItemCell(HtmlNodeCollection cells, HtmlNode[]? itemCells, int column, int itemStart)
    {
        if (itemCells is null)
        {
            return GetCellText(cells, column);
        }

        int index = column - itemStart;
        return index >= 0 && index < itemCells.Length ? ReadText(itemCells[index]) : "";
    }

    internal static string? GetExportModelName(string path)
    {
        if (path.Length < 5 || path[^4..].ToLowerInvariant() is not (".rvt" or ".rfa" or ".nwc" or ".nwd" or ".ifc" or ".dwg"))
        {
            return null;
        }

        int separator = path.LastIndexOfAny(['/', '\\']);
        return path[(separator + 1)..^4];
    }

    private static ClashStatus ReadStatus(string text) => text.ToLowerInvariant() switch
    {
        "new" or "новый" or "новая" or "создано" or "создать" => ClashStatus.New,
        "active" or "активный" or "активная" or "активно" or "активн." => ClashStatus.Active,
        "reviewed" or "проверено" or "проверен" or "проверена" or "рассмотрено" or "проанализировано" => ClashStatus.Reviewed,
        "approved" or "утверждено" or "утвержден" or "утверждена" or "одобрено" or "подтверждено" => ClashStatus.Approved,
        "resolved" or "разрешено" or "разрешен" or "разрешена" or "решено" or "решен" or "решена" or "устранено" or "устранена" or "исправлено" => ClashStatus.Resolved,
        _ => ClashStatus.Unknown,
    };

    private static string? ReadImagePath(string directory, string source)
    {
        source = Uri.UnescapeDataString(HtmlEntity.DeEntitize(source).Trim());
        string[] parts = source.Split(['/', '\\']);
        char[] invalidCharacters = Path.GetInvalidFileNameChars();
        if (parts.Any(part => part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal)
            || part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(invalidCharacters) >= 0))
        {
            return null;
        }

        string path = Path.Combine(directory, Path.Combine(parts));
        return File.Exists(path) ? path : null;
    }

    private static string GetCellText(HtmlNodeCollection cells, int index) =>
        index >= 0 && index < cells.Count ? ReadText(cells[index]) : "";

    private static string ReadText(HtmlNode? node) =>
        node is null ? "" : HtmlEntity.DeEntitize(node.InnerText).Trim();
}

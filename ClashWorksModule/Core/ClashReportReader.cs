using CommonUtils.FileSystem;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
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
        // Writing a status needs no screenshots; skipping them avoids one File.Exists per row on every click.
        public bool SkipImages { get; init; }
        // The screenshots of one test lie in one folder: its listing answers every row of the test.
        public Dictionary<string, HashSet<string>> ImageFolders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? SampleHeaders { get; set; }
        public string? SampleUnmatchedId { get; set; }
        public string? SampleMissingImage { get; set; }
        public HashSet<string> UnknownStatuses { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly record struct PendingIssue(ClashIssue Issue, string? MissingImage, string? UnknownStatus, HtmlNode? StatusCell);

    private const int MaxSampleLength = 80;

    private static readonly char[] _invalidFileNameChars = Path.GetInvalidFileNameChars();

    private static readonly char[] _pathSeparators = ['/', '\\'];

    private static readonly string[] _exportExtensions = [".nwc", ".rvt", ".nwd", ".ifc", ".dwg", ".rfa"];

    private static readonly Dictionary<string, ClashStatus> _statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["new"] = ClashStatus.New,
        ["новый"] = ClashStatus.New,
        ["новая"] = ClashStatus.New,
        ["создано"] = ClashStatus.New,
        ["создать"] = ClashStatus.New,
        ["active"] = ClashStatus.Active,
        ["активный"] = ClashStatus.Active,
        ["активная"] = ClashStatus.Active,
        ["активно"] = ClashStatus.Active,
        ["активн."] = ClashStatus.Active,
        ["reviewed"] = ClashStatus.Reviewed,
        ["проверено"] = ClashStatus.Reviewed,
        ["проверен"] = ClashStatus.Reviewed,
        ["проверена"] = ClashStatus.Reviewed,
        ["рассмотрено"] = ClashStatus.Reviewed,
        ["проанализировано"] = ClashStatus.Reviewed,
        ["approved"] = ClashStatus.Approved,
        ["утверждено"] = ClashStatus.Approved,
        ["утвержден"] = ClashStatus.Approved,
        ["утверждена"] = ClashStatus.Approved,
        ["одобрено"] = ClashStatus.Approved,
        ["подтверждено"] = ClashStatus.Approved,
        ["resolved"] = ClashStatus.Resolved,
        ["разрешено"] = ClashStatus.Resolved,
        ["разрешен"] = ClashStatus.Resolved,
        ["разрешена"] = ClashStatus.Resolved,
        ["решено"] = ClashStatus.Resolved,
        ["решен"] = ClashStatus.Resolved,
        ["решена"] = ClashStatus.Resolved,
        ["устранено"] = ClashStatus.Resolved,
        ["устранена"] = ClashStatus.Resolved,
        ["исправлено"] = ClashStatus.Resolved,
    };

    private static readonly (string English, string Russian)[] _itemClasses =
        [("item1Content", "элемент1Содержимое"), ("item2Content", "элемент2Содержимое")];

    private static readonly Regex _elementId = new(
        @"(?:Element ID|ID объекта|Идентификатор элемента|ИД элемента|Код элемента)\s*:\s*(?<id>[0-9]+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex _clashPoint = new(
        @"X:\s*(?<x>-?\d+(?:\.\d+)?)\s*,\s*Y:\s*(?<y>-?\d+(?:\.\d+)?)\s*,\s*Z:\s*(?<z>-?\d+(?:\.\d+)?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex _cyrillic = new(@"\p{IsCyrillic}", RegexOptions.CultureInvariant);

    public static IReadOnlyList<ClashTest> Read(string path, ILogger? logger = null)
    {
        var diagnostics = new ReadDiagnostics();
        // Parsing a large report takes seconds; from memory it leaves the file free for a Navisworks re-export.
        byte[] content = File.ReadAllBytes(path);
        HtmlDocument html = LoadDocument(content, diagnostics);
        List<ClashTest> tests = ReadTests(html, path, diagnostics, onIssue: null);
        LogReadSummary(path, logger, tests, diagnostics);
        return tests;
    }

    private static List<ClashTest> ReadTests(HtmlDocument html, string path, ReadDiagnostics diagnostics, Action<string, ClashIssue, HtmlNode?>? onIssue)
    {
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
                var issues = ReadRows(table, testName, reportDirectory, diagnostics, onIssue);
                if (issues.Count > 0)
                {
                    tests.Add(new ClashTest(testName, issues));
                }
            }
        }

        return tests;
    }

    /// <summary>
    /// Writes the Navisworks New, Active or Resolved status into the issues' rows of the report file, all of them or
    /// none. Each row is found again by clash identity under the current headers, so a re-exported or reordered report
    /// is never mis-written. New and Active never replace a reviewed, approved or resolved status found in the file.
    /// </summary>
    /// <exception cref="InvalidDataException">A clash is missing, ambiguous, has no status cell or has been decided in the current file.</exception>
    /// <exception cref="IOException">The report or its lock cannot be written.</exception>
    public static void WriteStatus(string path, IReadOnlyList<(ClashTest Test, ClashIssue Issue)> rows, ClashStatus value)
    {
        (string russian, string english) = value switch
        {
            ClashStatus.New => ("Создать", "New"),
            ClashStatus.Active => ("Активн.", "Active"),
            ClashStatus.Resolved => ("Исправлено", "Resolved"),
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
        };

        var matches = new Dictionary<(string Test, string Group, string? Fingerprint), (ClashIssue Issue, List<HtmlNode?> Cells)>();
        foreach ((ClashTest test, ClashIssue issue) in rows)
        {
            if (issue.RowFingerprint is null)
            {
                throw new InvalidDataException($"Clash {issue.Name} has no writable status cell.");
            }
            matches[(test.Name, issue.Group, issue.RowFingerprint)] = (issue, []);
        }

        // Held from read to replace so two reviewers on a shared report cannot drop each other's marks.
        using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        byte[] original = File.ReadAllBytes(path);
        var diagnostics = new ReadDiagnostics { SkipImages = true };
        HtmlDocument html = LoadDocument(original, diagnostics);
        _ = ReadTests(html, path, diagnostics, (testName, candidate, statusCell) =>
        {
            if (matches.TryGetValue((testName, candidate.Group, candidate.RowFingerprint), out var match))
            {
                match.Cells.Add(statusCell);
            }
        });

        var changes = new List<(HtmlNode Cell, string Content)>();
        foreach ((ClashIssue issue, List<HtmlNode?> cells) in matches.Values)
        {
            if (cells.Count != 1 || cells[0] is not { } cell)
            {
                throw new InvalidDataException($"Clash {issue.Name} matches {cells.Count} rows with a status cell in {path}.");
            }

            string current = ReadText(cell);
            // Another reviewer may have decided the clash since the import; reopening one the window knows as resolved is intended.
            ClashStatus found = ReadStatus(current);
            bool reopening = value == ClashStatus.Active && found == ClashStatus.Resolved && issue.Status == ClashStatus.Resolved;
            if (value != ClashStatus.Resolved && !reopening && found is ClashStatus.Reviewed or ClashStatus.Approved or ClashStatus.Resolved)
            {
                throw new InvalidDataException($"Clash {issue.Name} is already {current} in {path}.");
            }

            // shortcut: the language is taken from the current status text; an empty cell gets the English status.
            changes.Add((cell, _cyrillic.IsMatch(current) ? russian : english));
        }

        byte[] updated = ReplaceCellContents(original, diagnostics.Encoding, changes);

        string tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(updated, 0, updated.Length);
            }
            // Navisworks does not take our lock: a re-export written meanwhile must win over this mark.
            if (!original.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            {
                throw new InvalidDataException($"Report {path} was rewritten while the status was being saved.");
            }
            FileCleaner.MoveOver(tempPath, path);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
    }

    /// <summary>Rewrites only the cells' own text in the original bytes, so the rest of the report stays byte-identical.</summary>
    private static byte[] ReplaceCellContents(byte[] original, Encoding encoding, List<(HtmlNode Cell, string Content)> changes)
    {
        var strict = (Encoding)encoding.Clone();
        strict.EncoderFallback = EncoderFallback.ExceptionFallback;
        strict.DecoderFallback = DecoderFallback.ExceptionFallback;
        byte[] preamble = strict.GetPreamble();
        int skip = original.Length >= preamble.Length && original.AsSpan(0, preamble.Length).SequenceEqual(preamble) ? preamble.Length : 0;
        string text;
        try
        {
            text = strict.GetString(original, skip, original.Length - skip);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("The report encoding cannot be decoded without loss.", ex);
        }

        var result = new StringBuilder(text.Length);
        int copied = 0;
        foreach ((HtmlNode cell, string content) in changes.OrderBy(change => change.Cell.InnerStartIndex))
        {
            if (cell.InnerStartIndex < copied || cell.InnerStartIndex + cell.InnerLength > text.Length
                || !text.AsSpan(cell.InnerStartIndex, cell.InnerLength).SequenceEqual(cell.InnerHtml.AsSpan()))
            {
                throw new InvalidDataException("The status cell position could not be verified in the file.");
            }

            _ = result.Append(text, copied, cell.InnerStartIndex - copied);
            // Characters the file's encoding cannot hold are written as numeric HTML entities.
            if (CanEncode(strict, content))
            {
                _ = result.Append(content);
            }
            else
            {
                foreach (char character in content)
                {
                    if (CanEncode(strict, character))
                    {
                        _ = result.Append(character);
                    }
                    else
                    {
                        _ = result.Append("&#").Append((int)character).Append(';');
                    }
                }
            }
            copied = cell.InnerStartIndex + cell.InnerLength;
        }
        _ = result.Append(text, copied, text.Length - copied);

        byte[] body = strict.GetBytes(result.ToString());
        byte[] output = new byte[skip + body.Length];
        Array.Copy(original, output, skip);
        Array.Copy(body, 0, output, skip, body.Length);
        return output;
    }

    private static bool CanEncode(Encoding strict, string text)
    {
        try
        {
            _ = strict.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static bool CanEncode(Encoding strict, char character)
    {
        try
        {
            _ = strict.GetByteCount([character]);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static HtmlDocument LoadDocument(byte[] content, ReadDiagnostics diagnostics)
    {
        using var stream = new MemoryStream(content, writable: false);
        var html = new HtmlDocument { OptionEnableBreakLineForInnerText = true };
        html.Load(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        diagnostics.DeclaredEncoding = html.DeclaredEncoding;

        if (!HasBom(content) && diagnostics.DeclaredEncoding is not null && html.StreamEncoding is not null
            && diagnostics.DeclaredEncoding.CodePage != html.StreamEncoding.CodePage)
        {
            var reloaded = new HtmlDocument { OptionEnableBreakLineForInnerText = true };
            stream.Position = 0;
            reloaded.Load(stream, diagnostics.DeclaredEncoding, detectEncodingFromByteOrderMarks: false);
            diagnostics.Encoding = reloaded.StreamEncoding ?? diagnostics.DeclaredEncoding;
            return reloaded;
        }

        diagnostics.Encoding = html.StreamEncoding ?? Encoding.UTF8;
        return html;
    }

    // UTF-8, UTF-16 LE (UTF-32 LE starts the same), UTF-16 BE, UTF-32 BE.
    private static bool HasBom(byte[] content) =>
        content is [0xEF, 0xBB, 0xBF, ..] or [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] or [0x00, 0x00, 0xFE, 0xFF, ..];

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

    private static List<ClashIssue> ReadRows(HtmlNode table, string testName, string reportDirectory, ReadDiagnostics diagnostics, Action<string, ClashIssue, HtmlNode?>? onIssue)
    {
        HtmlNodeCollection? rows = table.SelectNodes("./tr|./thead/tr|./tbody/tr");
        var issues = new List<ClashIssue>(rows?.Count ?? 0);
        int nameColumn = -1;
        int statusColumn = -1;
        int groupColumn = -1;
        int commentColumn = -1;
        int pointColumn = -1;
        int columnsAfterComment = 0;
        int headerCellCount = 0;
        int headerGridWidth = 0;
        int statusGridColumn = -1;
        // A span reaching into other rows (rowspan, also 0 and across row groups) is not modelled: nothing in such a table is written.
        bool tableHasRowspan = table.Descendants().Any(node => node.Name is "td" or "th" && node.Attributes.Contains("rowspan"));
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
        var item1Buffer = new List<HtmlNode>();
        var item2Buffer = new List<HtmlNode>();
        var fingerprintBuffer = new StringBuilder();

        if (rows is not null)
        {
            foreach (HtmlNode row in rows)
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
                        pointColumn = Array.FindIndex(headers, header => header is "clash point" or "точка конфликта");
                        columnsAfterComment = cells.Count - commentColumn - 1;
                        headerCellCount = cells.Count;
                        headerGridWidth = MeasureRowGrid(cells, statusColumn, out statusGridColumn);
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
                List<HtmlNode>? item1Cells = FillItemCells(cells, item1Start, itemNumber: 1, item1Buffer);
                List<HtmlNode>? item2Cells = FillItemCells(cells, item2Start, itemNumber: 2, item2Buffer);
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
                    string? imagePath = diagnostics.SkipImages ? null : ReadImagePath(diagnostics, reportDirectory, source);
                    string? missingImage = imagePath is null && !string.IsNullOrWhiteSpace(source) ? source.Trim() : null;

                    string statusText = GetCellText(cells, statusColumn);
                    ClashStatus status = ReadStatus(statusText);
                    string? unknownStatus = status == ClashStatus.Unknown && statusText.Length > 0 ? statusText : null;

                    // Omitted item cells or spans carried over from other rows shift columns: only a row whose own status
                    // cell sits in the header's grid column, and whose grid is as wide as the header's, is writable.
                    bool writable = statusColumn >= 0 && cells.Count == headerCellCount && !tableHasRowspan
                        && cells[statusColumn].GetAttributeValue("colspan", 1) <= 1;
                    if (writable)
                    {
                        int gridWidth = MeasureRowGrid(cells, statusColumn, out int rowStatusGridColumn);
                        writable = gridWidth == headerGridWidth && rowStatusGridColumn == statusGridColumn;
                    }
                    HtmlNode? statusCell = writable ? cells[statusColumn] : null;
                    string? fingerprint = writable ? BuildRowFingerprint(cells, statusColumn, fingerprintBuffer) : null;
                    var issue = new ClashIssue(name, issueGroup, status, comment, first, second, imagePath, firstElementName, secondElementName, fingerprint,
                        ReadPoint(GetCellText(cells, pointColumn)));
                    return new PendingIssue(issue, missingImage, unknownStatus, statusCell);
                }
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
            onIssue?.Invoke(testName, pending.Issue, pending.StatusCell);
        }
    }

    /// <summary>Returns the row's total grid width from colspan and the grid column of <paramref name="targetColumn"/>.</summary>
    private static int MeasureRowGrid(HtmlNodeCollection cells, int targetColumn, out int targetGridStart)
    {
        int column = 0;
        targetGridStart = -1;
        for (int index = 0; index < cells.Count; index++)
        {
            if (index == targetColumn)
            {
                targetGridStart = column;
            }
            // 1000 is the HTML specification's own colspan limit.
            column += Math.Min(Math.Max(cells[index].GetAttributeValue("colspan", 1), 1), 1000);
        }

        return column;
    }

    private static string BuildRowFingerprint(HtmlNodeCollection cells, int statusColumn, StringBuilder buffer)
    {
        _ = buffer.Clear();
        bool wroteAny = false;
        for (int index = 0; index < cells.Count; index++)
        {
            if (index == statusColumn)
            {
                continue;
            }

            if (wroteAny)
            {
                _ = buffer.Append('\u001f');
            }
            _ = buffer.Append(ReadText(cells[index]));
            wroteAny = true;
        }
        return buffer.ToString();
    }

    private static string? ReadUnmatchedIdSample(HtmlNodeCollection cells, int[] idColumns, int[] itemStarts, bool standardRow)
    {
        var itemCellsBuffer = new List<HtmlNode>();
        for (int item = 0; item < idColumns.Length; item++)
        {
            if (idColumns[item] < 0)
            {
                continue;
            }

            int itemStart = standardRow ? itemStarts[item] : -1;
            List<HtmlNode>? itemCells = FillItemCells(cells, itemStart, itemNumber: item + 1, itemCellsBuffer);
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

    private static ClashElement? ReadElement(HtmlNodeCollection cells, IReadOnlyList<HtmlNode>? itemCells, int idColumn, int pathColumn, int itemStart)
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
        bool hasFile = TryFindModelFile(path.AsSpan(), out ReadOnlySpan<char> file, out ReadOnlySpan<char> pathBelowModel);
        string? extension = hasFile ? GetExportExtension(file) : null;
        if (extension is not (".rvt" or ".nwc"))
        {
            return new ClashElement(id, null, HasUnrecognizedPath: path.Length > 0);
        }

        string modelName = GetFileStem(file).ToString();
        string? revitPath = extension == ".rvt" && LinkFileRules.IsDiskPath(file) ? file.ToString() : null;
        string typeName = ReadTypeName(pathBelowModel);
        return new ClashElement(id, modelName, revitPath, TypeName: typeName);
    }

    /// <summary>
    /// The Revit type name in the path below the model file: Navisworks writes "family > type > family > solid".
    /// The report's own item name and type columns hold the material and "Solid" instead.
    /// </summary>
    private static string ReadTypeName(ReadOnlySpan<char> pathBelowModel)
    {
        string[] nodes = pathBelowModel.ToString().Split('>').Select(ClashGroupKey.NormalizeType).ToArray();
        for (int index = 1; index < nodes.Length - 1; index++)
        {
            string family = nodes[index - 1];
            if (family.Length > 0 && family == nodes[index + 1])
            {
                return nodes[index];
            }
        }

        return "";
    }

    private static bool TryFindModelFile(ReadOnlySpan<char> path, out ReadOnlySpan<char> file, out ReadOnlySpan<char> pathBelowModel)
    {
        file = default;
        pathBelowModel = default;
        bool hasModelFile = false;
        bool followsMarker = false;
        while (!path.IsEmpty)
        {
            int separator = path.IndexOf('>');
            ReadOnlySpan<char> node = (separator < 0 ? path : path[..separator]).Trim();
            path = separator < 0 ? default : path[(separator + 1)..];

            string? extension = GetExportExtension(node);
            if (extension is not null and not ".rfa")
            {
                bool isDiskRevit = extension == ".rvt" && LinkFileRules.IsDiskPath(node);
                bool isMarkedModel = followsMarker && extension != ".nwd";
                bool isModelFile = isDiskRevit || isMarkedModel;
                if (isModelFile || !hasModelFile)
                {
                    file = node;
                    pathBelowModel = path;
                    hasModelFile |= isModelFile;
                }
            }

            // An NWD is a container: keep the File/Файл marker so its inner model file still counts as marked.
            if (!(followsMarker && extension == ".nwd"))
            {
                followsMarker = node.Equals("Файл".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    || node.Equals("File".AsSpan(), StringComparison.OrdinalIgnoreCase);
            }
        }

        return !file.IsEmpty;
    }

    private static string ReadItemName(HtmlNodeCollection cells, IReadOnlyList<HtmlNode>? itemCells, int nameColumn, int itemStart) =>
        nameColumn < 0 ? "" : ReadItemCell(cells, itemCells, nameColumn, itemStart);

    private static string NormalizeHeader(HtmlNode cell) =>
        string.Join(" ", ReadText(cell).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static List<HtmlNode>? FillItemCells(HtmlNodeCollection cells, int itemStart, int itemNumber, List<HtmlNode> buffer)
    {
        if (itemStart < 0)
        {
            return null;
        }

        (string itemClass, string russianItemClass) = _itemClasses[itemNumber - 1];
        buffer.Clear();
        foreach (HtmlNode cell in cells)
        {
            if (cell.HasClass(itemClass) || cell.HasClass(russianItemClass))
            {
                buffer.Add(cell);
            }
        }
        return buffer;
    }

    private static string ReadItemCell(HtmlNodeCollection cells, IReadOnlyList<HtmlNode>? itemCells, int column, int itemStart)
    {
        if (itemCells is null)
        {
            return GetCellText(cells, column);
        }

        int index = column - itemStart;
        return index >= 0 && index < itemCells.Count ? ReadText(itemCells[index]) : "";
    }

    internal static string? GetExportModelName(string path) =>
        GetExportExtension(path.AsSpan()) is null ? null : GetFileStem(path.AsSpan()).ToString();

    /// <summary>Same test as <see cref="GetExportModelName"/> equal to <paramref name="name"/>, without building the string.</summary>
    internal static bool IsExportModel(string path, string name) =>
        GetExportExtension(path.AsSpan()) is not null
        && GetFileStem(path.AsSpan()).Equals(name.AsSpan(), StringComparison.OrdinalIgnoreCase);

    private static string? GetExportExtension(ReadOnlySpan<char> path)
    {
        if (path.Length < 5)
        {
            return null;
        }

        ReadOnlySpan<char> suffix = path[^4..];
        foreach (string extension in _exportExtensions)
        {
            if (suffix.Equals(extension.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return extension;
            }
        }

        return null;
    }

    private static ReadOnlySpan<char> GetFileStem(ReadOnlySpan<char> path) => path[(path.LastIndexOfAny('/', '\\') + 1)..^4];

    private static ClashStatus ReadStatus(string text) =>
        _statuses.TryGetValue(text, out ClashStatus status) ? status : ClashStatus.Unknown;

    // Navisworks keeps the screenshots in a folder next to the report's, so the source starts with "..".
    private static string? ReadImagePath(ReadDiagnostics diagnostics, string directory, string source)
    {
        string path;
        string? folder;
        try
        {
            source = Uri.UnescapeDataString(HtmlEntity.DeEntitize(source).Trim());
            string[] parts = source.Split(_pathSeparators);
            bool hasUnsafePart = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part is not ("." or "..")
                    && (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal)
                        || part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(_invalidFileNameChars) >= 0))
                {
                    hasUnsafePart = true;
                    break;
                }
            }
            if (hasUnsafePart || parts[^1] is "." or "..")
            {
                return null;
            }
            string relativePath = Path.Combine(parts);
            path = Path.GetFullPath(Path.Combine(directory, relativePath));
            folder = Path.GetDirectoryName(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UriFormatException)
        {
            return null;
        }
        if (folder is null)
        {
            return null;
        }
        if (!diagnostics.ImageFolders.TryGetValue(folder, out HashSet<string>? files))
        {
            files = ListFiles(folder);
            diagnostics.ImageFolders.Add(folder, files);
        }

        return files.Contains(Path.GetFileName(path)) ? path : null;
    }

    // One listing of the folder serves every row in it; a file check per clash would be a network round trip each.
    private static HashSet<string> ListFiles(string folder)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                _ = files.Add(Path.GetFileName(file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed holds no screenshot; the read summary reports them as missing.
        }

        return files;
    }

    // "X:77.013, Y:-11.175, Z:24.395" in the report's units.
    // shortcut: assumes metres (Navisworks' default); a point in other units lands far from the element and the zoom falls back to the whole element.
    private static (double X, double Y, double Z)? ReadPoint(string text)
    {
        Match match = _clashPoint.Match(text);
        return match.Success && TryParse(match.Groups["x"].Value, out double x)
            && TryParse(match.Groups["y"].Value, out double y) && TryParse(match.Groups["z"].Value, out double z)
            ? (x, y, z)
            : null;

        static bool TryParse(string value, out double coordinate) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate)
            && !double.IsNaN(coordinate) && !double.IsInfinity(coordinate);
    }

    private static string GetCellText(HtmlNodeCollection cells, int index) =>
        index >= 0 && index < cells.Count ? ReadText(cells[index]) : "";

    private static string ReadText(HtmlNode? node) =>
        node is null ? "" : HtmlEntity.DeEntitize(node.InnerText).Trim();
}

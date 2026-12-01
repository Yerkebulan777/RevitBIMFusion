using HtmlAgilityPack;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal static class ClashReportReader
{
    private static readonly Regex _elementId = new(
        @"(?:Element ID|ID объекта|Идентификатор элемента|ИД элемента|Код элемента)\s*:\s*(?<id>[0-9]+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ClashTest> Read(string path)
    {
        var html = new HtmlDocument { OptionEnableBreakLineForInnerText = true };
        html.DetectEncodingAndLoad(path);
        string reportDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var tests = new List<ClashTest>();
        string testName = Path.GetFileNameWithoutExtension(path);

        foreach (HtmlNode table in html.DocumentNode.Descendants("table"))
        {
            if (table.HasClass("testSummaryTable"))
            {
                HtmlNode? nameCell = table.Descendants("td").FirstOrDefault(cell => cell.HasClass("testName"));
                string name = ReadText(nameCell);
                testName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name;
            }
            else if (table.HasClass("mainTable"))
            {
                var issues = ReadRows(table, reportDirectory);
                if (issues.Count > 0)
                {
                    tests.Add(new ClashTest(testName, issues));
                }
            }
        }

        return tests;
    }

    private static List<ClashIssue> ReadRows(HtmlNode table, string reportDirectory)
    {
        var issues = new List<ClashIssue>();
        int nameColumn = -1;
        int statusColumn = -1;
        int groupColumn = -1;
        int commentColumn = -1;
        int columnsAfterComment = 0;
        int[] idColumns = [-1, -1];
        int[] pathColumns = [-1, -1];
        int[] itemStarts = [-1, -1];
        string groupName = "";
        string groupComment = "";
        ClashIssue? groupWithoutChildren = null;

        foreach (HtmlNode row in table.SelectNodes("./tr|./thead/tr|./tbody/tr") ?? Enumerable.Empty<HtmlNode>())
        {
            HtmlNodeCollection? cells = row.SelectNodes("./td|./th");
            if (cells is null)
            {
                continue;
            }

            if (nameColumn < 0 || row.HasClass("headerRow"))
            {
                string[] headers = cells.Select(cell => ReadText(cell).ToLowerInvariant()).ToArray();
                int headerNameColumn = Array.FindIndex(headers, header => header is
                    "clash name" or "наименование конфликта" or "имя конфликта" or "имя коллизии");
                if (headerNameColumn >= 0)
                {
                    nameColumn = headerNameColumn;
                    statusColumn = Array.FindIndex(headers, header => header is "status" or "статус");
                    groupColumn = Array.FindIndex(headers, header => header is "clash group" or "группа конфликтов");
                    commentColumn = Array.FindIndex(headers, header => header is "comments" or "комментарии");
                    columnsAfterComment = cells.Count - commentColumn - 1;
                    idColumns = FindItemColumns(cells, headers, header => header is "item id" or "идентификатор элемента" or "id объекта");
                    pathColumns = FindItemColumns(cells, headers, header => header is "path" or "item path" or "путь");
                    HtmlNode[] headerCells = cells.ToArray();
                    itemStarts[0] = Array.FindIndex(headerCells, cell => cell.HasClass("item1Header"));
                    itemStarts[1] = Array.FindIndex(headerCells, cell => cell.HasClass("item2Header"));
                }

                continue;
            }

            bool isChild = row.HasClass("childRow") || row.HasClass("childRowLast");
            if (groupWithoutChildren is not null && !isChild)
            {
                issues.Add(groupWithoutChildren);
                groupWithoutChildren = null;
            }

            // Navisworks leaves out item cells when an object or its quick properties are absent.
            bool standardRow = cells[0].HasClass("contentCell") || cells[0].HasClass("clashGroupCell");
            int actualCommentColumn = standardRow && commentColumn >= 0
                ? cells.Count - columnsAfterComment - 1
                : commentColumn;
            string name = GetCellText(cells, nameColumn);
            string comment = GetCellText(cells, actualCommentColumn);
            ClashElement? first = ReadElement(cells, idColumns[0], pathColumns[0], standardRow ? itemStarts[0] : -1, itemNumber: 1);
            ClashElement? second = ReadElement(cells, idColumns[1], pathColumns[1], standardRow ? itemStarts[1] : -1, itemNumber: 2);
            if (row.HasClass("clashGroupRow"))
            {
                groupName = name;
                groupComment = comment;
                if (name.Length > 0 && (first is not null || second is not null))
                {
                    groupWithoutChildren = CreateIssue(name, "", comment, first, second);
                }
                continue;
            }

            if (name.Length == 0 || (first is null && second is null))
            {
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

            issues.Add(CreateIssue(name, group, comment, first, second));

            ClashIssue CreateIssue(string issueName, string issueGroup, string issueComment, ClashElement? item1, ClashElement? item2)
            {
                string source = row.SelectSingleNode(".//img")?.GetAttributeValue("src", "") ?? "";
                string? imagePath = ReadImagePath(reportDirectory, source);
                ClashStatus status = ReadStatus(GetCellText(cells, statusColumn));
                return new ClashIssue(issueName, issueGroup, status, issueComment, item1, item2, imagePath);
            }
        }

        if (groupWithoutChildren is not null)
        {
            issues.Add(groupWithoutChildren);
        }
        return issues;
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

            if (cells[index].HasClass("item1Header"))
            {
                if (columns[0] < 0)
                {
                    columns[0] = index;
                }
            }
            else if (cells[index].HasClass("item2Header"))
            {
                if (columns[1] < 0)
                {
                    columns[1] = index;
                }
            }
            else
            {
                unlabelled.Enqueue(index);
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

    private static ClashElement? ReadElement(
        HtmlNodeCollection cells, int idColumn, int pathColumn, int itemStart, int itemNumber)
    {
        if (idColumn < 0)
        {
            return null;
        }

        string itemClass = $"item{itemNumber}Content";
        string russianItemClass = $"элемент{itemNumber}Содержимое";
        HtmlNode[]? itemCells = itemStart >= 0
            ? cells.Where(cell => cell.HasClass(itemClass) || cell.HasClass(russianItemClass)).ToArray()
            : null;
        string text = ReadItemCell(idColumn);
        Match match = _elementId.Match(text);
        if (!match.Success || !long.TryParse(match.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id == 0)
        {
            return null;
        }

        string path = pathColumn >= 0 ? ReadItemCell(pathColumn) : "";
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

        string ReadItemCell(int column)
        {
            if (itemCells is null)
            {
                return GetCellText(cells, column);
            }

            int index = column - itemStart;
            return index >= 0 && index < itemCells.Length ? ReadText(itemCells[index]) : "";
        }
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
        "new" or "новый" or "новая" or "создано" => ClashStatus.New,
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

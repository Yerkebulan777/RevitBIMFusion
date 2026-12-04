using System.Text.RegularExpressions;
using iTextSharp.text.pdf;

namespace DrawingExportModule.Services;

internal sealed class PdfAlbumOutline
{
    private sealed record SheetBookmark(string Number, string Title, int Page)
    {
        public List<(string Title, int Page)> Headings { get; } = [];
    }

    private static readonly Regex Caption = new(
        """
        ^
        (?:
            (?<kind>таблица|табл\.|рисунок|рис\.|table|figure|fig\.) \s+ [\p{L}]?\d+(?:[.-]\d+)*[\p{L}]?
            | (?<kind>узел|detail) \s+ (?:№\s*)?
              (?:[\p{L}]?\d+[\p{L}]?|\p{L})(?:[.-](?:[\p{L}]?\d+[\p{L}]?|\p{L}))*
            | \d+(?:[.-]\d+)*\s*[-–—]\s*(?<kind>кесте|сурет|түйін)
        )
        (?:\s*[-–—.:]\s*\S.*)?$
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex Whitespace = new(@"\s+");

    private readonly List<SheetBookmark> _sheets = [];
    private readonly List<(string Title, int Page)> _tables = [];
    private readonly List<(string Title, int Page)> _figures = [];
    private readonly List<(string Title, int Page)> _details = [];
    private readonly Dictionary<string, PdfSheetEntryKind> _sheetKindsByTitle = new(StringComparer.OrdinalIgnoreCase);

    public void AddPage(PdfReader reader, int sourcePage, int albumPage, PdfAlbumSheet sheet)
    {
        Dictionary<string, PdfSheetEntry> entriesByTitle = new(StringComparer.OrdinalIgnoreCase);
        if (sourcePage == 1)
        {
            _sheetKindsByTitle.Clear();
            string number = SingleLine(sheet.Number);
            string name = SingleLine(sheet.Name);
            string title = $"{number} - {name}";
            _sheets.Add(new SheetBookmark(number, title, albumPage));
            foreach (PdfSheetEntry entry in sheet.Entries)
            {
                AddEntry(entriesByTitle, entry);
            }
        }

        foreach ((string title, double right, double top) in PdfTextLines.Read(reader, sourcePage))
        {
            Match caption = Caption.Match(title);
            if (!caption.Success)
            {
                continue;
            }

            string label = caption.Groups["kind"].Value.ToLowerInvariant();
            PdfSheetEntryKind kind = label switch
            {
                "таблица" or "табл." or "table" or "кесте" => PdfSheetEntryKind.Table,
                "узел" or "detail" or "түйін" => PdfSheetEntryKind.Detail,
                _ => PdfSheetEntryKind.Figure,
            };
            AddEntry(entriesByTitle, new PdfSheetEntry(title, kind, right, top));
        }

        SheetBookmark bookmark = _sheets[^1];
        var headings = entriesByTitle.Values.Where(entry => entry.Kind != PdfSheetEntryKind.Figure);
        foreach (PdfSheetEntry entry in PdfSheetEntry.InReadingOrder(headings))
        {
            PdfSheetEntryKind headingKinds = entry.Kind & ~PdfSheetEntryKind.Figure;
            PdfSheetEntryKind previousKinds = RememberKinds(entry.Title, headingKinds);
            PdfSheetEntryKind newKinds = headingKinds & ~previousKinds;
            if (newKinds == 0)
            {
                continue;
            }

            string title = $"{entry.Title} (лист {bookmark.Number})";
            if ((newKinds & PdfSheetEntryKind.Table) != 0)
            {
                _tables.Add((title, albumPage));
            }

            if ((newKinds & PdfSheetEntryKind.Detail) != 0)
            {
                _details.Add((title, albumPage));
            }

            if ((previousKinds & ~PdfSheetEntryKind.Figure) == 0)
            {
                bookmark.Headings.Add((entry.Title, albumPage));
            }
        }

        var figures = entriesByTitle.Values.Where(entry => (entry.Kind & PdfSheetEntryKind.Figure) != 0);
        foreach (PdfSheetEntry entry in PdfSheetEntry.InReadingOrder(figures))
        {
            PdfSheetEntryKind previousKinds = RememberKinds(entry.Title, PdfSheetEntryKind.Figure);
            if ((previousKinds & PdfSheetEntryKind.Figure) == 0)
            {
                _figures.Add(($"{entry.Title} (лист {bookmark.Number})", albumPage));
            }
        }
    }

    public void Write(PdfCopy copy, string albumTitle)
    {
        if (_sheets.Count == 0)
        {
            return;
        }

        PdfAction firstPage = GoToPage(copy, _sheets[0].Page);
        PdfOutline album = new(copy.RootOutline, firstPage, albumTitle, true);
        foreach (SheetBookmark sheet in _sheets)
        {
            PdfAction goToSheet = GoToPage(copy, sheet.Page);
            var sheetOutline = new PdfOutline(album, goToSheet, sheet.Title, true);
            foreach ((string title, int page) in sheet.Headings)
            {
                PdfAction action = GoToPage(copy, page);
                _ = new PdfOutline(sheetOutline, action, title);
            }
        }

        AddSection(copy, album, "Перечень таблиц", _tables);
        AddSection(copy, album, "Перечень рисунков", _figures);
        AddSection(copy, album, "Оглавление узлов", _details);
    }

    private PdfSheetEntryKind RememberKinds(string title, PdfSheetEntryKind kinds)
    {
        _ = _sheetKindsByTitle.TryGetValue(title, out PdfSheetEntryKind previous);
        _sheetKindsByTitle[title] = previous | kinds;
        return previous;
    }

    private static void AddEntry(Dictionary<string, PdfSheetEntry> entriesByTitle, PdfSheetEntry entry)
    {
        string title = SingleLine(entry.Title);
        if (title.Length == 0)
        {
            return;
        }

        if (entriesByTitle.TryGetValue(title, out PdfSheetEntry previous))
        {
            bool useNewPosition = previous.Kind == PdfSheetEntryKind.Figure && entry.Kind != PdfSheetEntryKind.Figure;
            PdfSheetEntry position = useNewPosition ? entry : previous;
            entriesByTitle[title] = position with { Title = previous.Title, Kind = previous.Kind | entry.Kind };
            return;
        }

        entriesByTitle.Add(title, entry with { Title = title });
    }

    private static string SingleLine(string text) => Whitespace.Replace(text, " ").Trim();

    private static void AddSection(
        PdfCopy copy, PdfOutline parent, string title, List<(string Title, int Page)> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        PdfAction firstPage = GoToPage(copy, entries[0].Page);
        PdfOutline section = new(parent, firstPage, title, false);
        foreach ((string entryTitle, int page) in entries)
        {
            PdfAction action = GoToPage(copy, page);
            _ = new PdfOutline(section, action, entryTitle);
        }
    }

    private static PdfAction GoToPage(PdfCopy copy, int page)
    {
        PdfDestination destination = new(PdfDestination.FIT);
        return PdfAction.GotoLocalPage(page, destination, copy);
    }
}

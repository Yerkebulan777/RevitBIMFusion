using DrawingExportModule.Services;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using PdfDocument = iTextSharp.text.Document;
using PdfElement = iTextSharp.text.Element;

namespace AutoDimensionModule.Tests;

public sealed class PdfAlbumTests
{
    // Каждая ссылка itextsharp должна лежать рядом: иначе в Revit её ищут чужие AssemblyResolve и роняют PdfCopy.
    [Fact]
    public void ItextSharpReferencesShipWithPackage()
    {
        foreach (System.Reflection.AssemblyName reference in typeof(PdfCopy).Assembly.GetReferencedAssemblies())
        {
            if (reference.Name is null or "mscorlib" or "netstandard" || reference.Name.StartsWith("System", StringComparison.Ordinal))
            {
                continue;
            }

            // Revit без binding redirects: нужна именно эта версия сборки, иначе снова AssemblyResolve.
            string path = Path.Combine(AppContext.BaseDirectory, reference.Name + ".dll");
            Assert.True(File.Exists(path), reference.Name);
            Assert.Equal(reference.Version, System.Reflection.AssemblyName.GetAssemblyName(path).Version);
        }
    }

    [Fact]
    public void SheetBookmarkShowsHeadingsInRightToLeftRowsAndKeepsPageTargets()
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string first = Path.Combine(directory, "first.pdf");
        string second = Path.Combine(directory, "second.pdf");
        string third = Path.Combine(directory, "third.pdf");
        string albumPath = Path.Combine(directory, "Альбом КЖ.pdf");
        WritePdf(first, PageSize.A4,
            [("Detail 1 - Anchor", 40, 725), ("Table 3 - Bolts", 420, 725), ("Detail 6", 400, 645), ("Figure 1", 40, 580)],
            [("Detail 7", 40, 725), ("DETAIL  1 - anchor", 400, 710), ("TABLE 3 - Bolts", 40, 650), ("FIGURE 1", 40, 580)]);
        WritePdf(second, PageSize.A4.Rotate(),
            [("Detail B - Left", 90, 519), ("Detail A-A - Right", 660, 520), ("Detail 9 - Bottom", 700, 410),
                ("Detail 1 - Anchor", 40, 380)]);
        WritePdf(third, PageSize.A4, [("Drawing without headings", 40, 500)]);

        PdfAlbumSheet[] sheets =
        [
            new(" 10 ", " План:\nэтаж  1 ", first,
            [
                new("Нижний узел", PdfSheetEntryKind.Detail, 190, 235),
                new("Спецификация\t арматуры", PdfSheetEntryKind.Table, 90, 251),
                new("Верхний узел", PdfSheetEntryKind.View | PdfSheetEntryKind.Detail | PdfSheetEntryKind.Figure, 135, 254),
                new("Detail 1 - Anchor", PdfSheetEntryKind.Detail, 45, 254),
                new("Обычный вид", PdfSheetEntryKind.View | PdfSheetEntryKind.Figure, 150, 254),
                new(" обычный   вид ", PdfSheetEntryKind.View | PdfSheetEntryKind.Figure, 50, 220),
                new("Изображение", PdfSheetEntryKind.Figure, 155, 259),
            ]),
            new("2", "Разрез", second,
                [new("Обычный вид", PdfSheetEntryKind.View | PdfSheetEntryKind.Figure, 150, 100)]),
            new("3", "Общие данные", third, []),
        ];

        Assert.True(PdfFilesMerger.TryCombine(sheets, albumPath, NullLogger.Instance, out int merged, out string? reason), reason);
        Assert.Equal(3, merged);
        using PdfReader reader = new(albumPath);
        Assert.Equal(4, reader.NumberOfPages);
        Assert.Equal(90, reader.GetPageRotation(3));

        Dictionary<string, object> album = Assert.Single(SimpleBookmark.GetBookmark(reader));
        AssertBookmark(album, "Альбом КЖ", 1);
        IList<Dictionary<string, object>> contents = Children(album);
        AssertBookmark(contents[0], "10 - План: этаж 1", 1);
        Assert.Collection(Children(contents[0]),
            entry => AssertBookmark(entry, "Table 3 - Bolts", 1),
            entry => AssertBookmark(entry, "Обычный вид", 1),
            entry => AssertBookmark(entry, "Верхний узел", 1),
            entry => AssertBookmark(entry, "Спецификация арматуры", 1),
            entry => AssertBookmark(entry, "Detail 1 - Anchor", 1),
            entry => AssertBookmark(entry, "Нижний узел", 1),
            entry => AssertBookmark(entry, "Detail 6", 1),
            entry => AssertBookmark(entry, "Detail 7", 2));
        AssertBookmark(contents[1], "2 - Разрез", 3);
        Assert.Collection(Children(contents[1]),
            entry => AssertBookmark(entry, "Detail A-A - Right", 3),
            entry => AssertBookmark(entry, "Detail B - Left", 3),
            entry => AssertBookmark(entry, "Detail 9 - Bottom", 3),
            entry => AssertBookmark(entry, "Detail 1 - Anchor", 3),
            entry => AssertBookmark(entry, "Обычный вид", 3));
        AssertBookmark(contents[2], "3 - Общие данные", 4);
        Assert.DoesNotContain("Kids", contents[2].Keys);

        AssertUniqueBookmark(contents[3], "Table 3 - Bolts (лист 10)", 1);
        AssertUniqueBookmark(contents[4], "Figure 1 (лист 10)", 1);
        AssertUniqueBookmark(contents[4], "Обычный вид (лист 2)", 3);
        AssertUniqueBookmark(contents[5], "Detail 1 - Anchor (лист 10)", 1);
        AssertUniqueBookmark(contents[5], "Detail 1 - Anchor (лист 2)", 3);
        AssertBookmark(Children(contents[5])[4], "Detail 7 (лист 10)", 2);
    }

    [Fact]
    public void IncompleteMergeLeavesExistingAlbumIntact()
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string source = Path.Combine(directory, "source.pdf");
        string albumPath = Path.Combine(directory, "album.pdf");
        WritePdf(source, PageSize.A4, [("Detail 1", 40, 725)]);
        File.Copy(source, albumPath);
        byte[] original = File.ReadAllBytes(albumPath);
        PdfAlbumSheet[] sheets =
        [
            new("1", "Первый", source, []),
            new("2", "Второй", Path.Combine(directory, "missing.pdf"), []),
        ];

        Assert.False(PdfFilesMerger.TryCombine(sheets, albumPath, NullLogger.Instance, out int merged, out _));
        Assert.Equal(1, merged);
        Assert.Equal(original, File.ReadAllBytes(albumPath));
        Assert.Empty(Directory.EnumerateFiles(directory, "*.tmp"));
    }

    private static void WritePdf(string path, Rectangle size, params (string Text, float X, float Y)[][] pages)
    {
        using FileStream stream = File.Create(path);
        using PdfDocument document = new(size);
        using PdfWriter writer = PdfWriter.GetInstance(document, stream);
        writer.CloseStream = false;
        document.Open();

        Font font = new(Font.FontFamily.HELVETICA, 10);
        foreach (var page in pages)
        {
            _ = document.NewPage();
            foreach ((string text, float x, float y) in page)
            {
                Phrase caption = new(text, font);
                ColumnText.ShowTextAligned(writer.DirectContent, PdfElement.ALIGN_LEFT, caption, x, y, 0);
            }
        }

        document.Close();
    }

    private static IList<Dictionary<string, object>> Children(Dictionary<string, object> bookmark) =>
        Assert.IsAssignableFrom<IList<Dictionary<string, object>>>(bookmark["Kids"]);

    private static void AssertUniqueBookmark(Dictionary<string, object> parent, string title, int page)
    {
        Dictionary<string, object> bookmark = Assert.Single(Children(parent),
            entry => string.Equals((string)entry["Title"], title, StringComparison.OrdinalIgnoreCase));

        AssertBookmark(bookmark, title, page);
    }

    private static void AssertBookmark(Dictionary<string, object> bookmark, string title, int page)
    {
        Assert.Equal(title, bookmark["Title"]);
        Assert.Equal("GoTo", bookmark["Action"]);
        Assert.StartsWith($"{page} ", Assert.IsType<string>(bookmark["Page"]));
    }
}

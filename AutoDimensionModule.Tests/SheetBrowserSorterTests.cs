using RevitUtils.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SheetBrowserSorterTests
{
    [Fact]
    public void MixedSheetMarksFollowBrowserNaturalOrder()
    {
        string[] input = ["АР-10", "АР-2", "АР-1"];

        List<string> ordered = SheetBrowserSorter.Sort(input, mark => SheetBrowserSortKey.FromText([], mark));

        Assert.Equal(["АР-1", "АР-2", "АР-10"], ordered);
    }

    [Fact]
    public void NumericSheetNumbersFollowBrowserNotLexicographic()
    {
        string[] input = ["10", "1", "2"];

        List<string> ordered = SheetBrowserSorter.Sort(input, number => SheetBrowserSortKey.FromText([], number));

        Assert.Equal(["1", "2", "10"], ordered);
    }

    [Fact]
    public void FolderNamesComeBeforeSheetNumbers()
    {
        (string Folder, string Number)[] input =
        [
            ("КЖ", "1"),
            ("АР", "10"),
            ("АР", "2"),
        ];

        List<(string Folder, string Number)> ordered = SheetBrowserSorter.Sort(
            input,
            sheet => SheetBrowserSortKey.FromText([sheet.Folder], sheet.Number));

        Assert.Equal(["АР-2", "АР-10", "КЖ-1"], Labels(ordered));
    }

    [Fact]
    public void DescendingInvertsLeafNotFolders()
    {
        (string Folder, string Number)[] input =
        [
            ("АР", "1"),
            ("КЖ", "1"),
            ("АР", "2"),
        ];

        List<(string Folder, string Number)> ordered = SheetBrowserSorter.Sort(
            input,
            sheet => SheetBrowserSortKey.FromText([sheet.Folder], sheet.Number),
            descending: true);

        Assert.Equal(["АР-2", "АР-1", "КЖ-1"], Labels(ordered));
    }

    [Fact]
    public void EqualKeysKeepOriginalOrder()
    {
        string[] input = ["first", "second"];

        List<string> ordered = SheetBrowserSorter.Sort(input, _ => SheetBrowserSortKey.FromText(["АР"], "1"));

        Assert.Equal(["first", "second"], ordered);
    }

    [Fact]
    public void ShorterFolderPathComesBeforeLongerPrefix()
    {
        string[][] input =
        [
            ["АР", "План"],
            ["АР"],
        ];

        List<string[]> ordered = SheetBrowserSorter.Sort(
            input,
            path => SheetBrowserSortKey.FromText(path, "1"));

        Assert.Equal(["АР", "АР/План"], [.. ordered.Select(path => string.Join("/", path))]);
    }

    [Theory]
    [InlineData("АР")]
    [InlineData("КЖ")]
    [InlineData("OV")]
    [InlineData("АР КЖ")]
    [InlineData(" Рабочие чертежи ")]
    [InlineData("АР1")]
    [InlineData("КЖ 01")]
    [InlineData("ОВ.СО")]
    [InlineData("ОВ,СО")]
    [InlineData("АР.")]
    [InlineData("АР,1")]
    public void FoldersWithLettersAreExportable(string folderName) =>
        Assert.False(SheetBrowserSorter.RejectsExport(folderName));

    [Theory]
    [InlineData("???")]
    [InlineData("?")]
    [InlineData("\uFFFD\uFFFD\uFFFD")]
    [InlineData("01")]
    [InlineData("??? ???")]
    [InlineData("#Not Placed")]
    [InlineData("АР#")]
    [InlineData("АР???")]
    [InlineData("АР?")]
    [InlineData("АР;")]
    public void FoldersWithoutLettersOrWithPunctuationRejectExport(string folderName) =>
        Assert.True(SheetBrowserSorter.RejectsExport(folderName));

    private static List<string> Labels(IEnumerable<(string Folder, string Number)> sheets) =>
        [.. sheets.Select(sheet => $"{sheet.Folder}-{sheet.Number}")];
}

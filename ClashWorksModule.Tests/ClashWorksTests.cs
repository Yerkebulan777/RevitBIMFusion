using ClashWorksModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashWorksTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("clashworks-").FullName;

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void RepeatedFocusOnSameClashAlternatesElementAndZone(bool sameClash, bool lastWasZone, bool expectZone)
    {
        ClashFocusMode last = lastWasZone ? ClashFocusMode.ClashZone : ClashFocusMode.LocalElement;
        Assert.Equal(expectZone ? ClashFocusMode.ClashZone : ClashFocusMode.LocalElement, ClashFocusModes.Next(sameClash, last));
    }

    [Fact]
    public void ReadsReorderedRussianColumnsWithGroupsAnd64BitElementIds()
    {
        string path = Path.Combine(_directory, "test.html");
        File.WriteAllText(path, """
            <table class="testSummaryTable"><tr><td class="testName">ОВ &amp; АР</td></tr></table>
            <table class="mainTable"><tbody>
             <tr class="headerRow"><td class="item1HeaderGroup">Элемент 1</td><td>Элемент 2</td></tr>
             <tr class="headerRow"><td class="item2Header">Идентификатор элемента</td><td>Наименование конфликта</td>
              <td>Комментарии</td><td class="item2Header">Путь</td><td>Статус</td>
              <td class="item1Header">Идентификатор элемента</td></tr>
             <tr class="clashGroupRow"><td></td><td>Подвал</td><td>Проверить отметку</td><td></td><td></td><td></td></tr>
             <tr class="childRowLast"><td><i>Element ID</i>: 5000000000</td><td>Труба</td><td>Участок А</td>
              <td>Отчёт.nwd &gt; ОВ.nwc &gt; ОВ.rvt &gt; Трубы</td><td>Активная</td><td>GUID: 555</td></tr>
             <tr class="contentRow"><td><i>Element ID</i>: 7</td><td>Стена</td><td></td><td></td>
              <td>New</td><td>Element ID: 22</td></tr>
            </tbody></table>
            """);

        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        Assert.Equal("ОВ & АР", test.Name);
        Assert.Collection(test.Issues, grouped =>
        {
            Assert.Equal("Подвал", grouped.Group);
            Assert.Equal("Проверить отметку\n\nУчасток А", grouped.Comment);
            Assert.Equal(ClashStatus.Active, grouped.Status);
            Assert.Null(grouped.FirstElement);
            Assert.Equal(new ClashElement(5000000000, "ОВ"), grouped.SecondElement);
        }, standalone =>
        {
            Assert.Empty(standalone.Group);
            Assert.Equal(new ClashElement(22, null), standalone.FirstElement);
            Assert.Equal(ClashStatus.New, standalone.Status);
        });
    }

    [Theory]
    [InlineData("item2Content")]
    [InlineData("элемент2Содержимое")]
    public void ReadsGroupCommentsAndPreservesItemSideWhenNavisworksOmitsCells(string itemClass)
    {
        string path = Path.Combine(_directory, "group.html");
        File.WriteAllText(path, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Status</td><td class="item1Header">Item ID</td>
              <td class="item1Header">Path</td><td class="item2Header">Item ID</td><td class="item2Header">Path</td>
              <td>Comments</td><td>Task</td></tr>
             <tr class="clashGroupRow"><td class="clashGroupCell">Level 1</td><td></td><td>Check level</td><td></td></tr>
             <tr class="childRowLast"><td class="contentCell">Clash 1</td><td>Active</td>
              <td class="{{itemClass}}">Element ID: 202</td><td class="{{itemClass}}">Host.nwc &gt; Link.rvt</td>
              <td>Check position</td><td></td></tr>
            </table>
            """);

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Equal("Level 1", issue.Group);
        Assert.Equal("Check level\n\nCheck position", issue.Comment);
        Assert.Null(issue.FirstElement);
        Assert.Equal(new ClashElement(202, "Link"), issue.SecondElement);
    }

    [Fact]
    public void ReportIsFreeBeforeReadReturns()
    {
        string report = Path.Combine(_directory, "test.html");
        File.WriteAllText(report, "<table class=\"mainTable\"></table>");
        // The summary is logged before Read returns: an exclusive open throws there if the report is still held.
        var logger = new TestLogger
        {
            OnLog = () => new FileStream(report, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(),
        };

        _ = ClashReportReader.Read(report, logger);

        Assert.NotEmpty(logger.Entries);
    }

    [Fact]
    public void ImportsRussianIdentifiersStatusesAndEscapedImages()
    {
        string report = Path.Combine(_directory, "test.html");
        string screenshot = Path.Combine(_directory, "снимок.jpg");
        File.WriteAllText(screenshot, "");
        string escapedImageName = Uri.EscapeDataString(Path.GetFileName(screenshot));
        File.WriteAllText(report, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Наименование конфликта</td><td>Статус</td><td>Идентификатор элемента</td><td>Изображение</td></tr>
             <tr><td>1</td><td>Активн.</td><td><i>ID объекта</i>: 101</td><td><img src="{{escapedImageName}}"></td></tr>
             <tr><td>2</td><td>Проанализировано</td><td>ID объекта: 102</td><td></td></tr>
             <tr><td>3</td><td>Исправлено</td><td>ID объекта: 103</td><td></td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> issues = Assert.Single(ClashReportReader.Read(report)).Issues;
        Assert.Equal([ClashStatus.Active, ClashStatus.Reviewed, ClashStatus.Resolved], issues.Select(issue => issue.Status));
        Assert.Equal(new ClashElement(101, null), issues[0].FirstElement);
        Assert.Equal(screenshot, issues[0].ImagePath);
    }

    [Fact]
    public void ReadsScreenshotsFromTheSiblingImagesFolderAndIgnoresUnresolvableSources()
    {
        // Navisworks writes the report into one folder and its screenshots into a sibling one, so the source starts with "..".
        string reports = Path.Combine(_directory, "Reports");
        string screenshots = Path.Combine(_directory, "Images", "HTML", "ОВ Воздуховоды");
        _ = Directory.CreateDirectory(reports);
        _ = Directory.CreateDirectory(screenshots);
        string screenshot = Path.Combine(screenshots, "cd000001.jpg");
        File.WriteAllText(screenshot, "");
        string source = "../Images/HTML/" + Uri.EscapeDataString("ОВ Воздуховоды") + "/cd000001.jpg";
        string report = Path.Combine(reports, "report.html");
        File.WriteAllText(report, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td colspan="2" class="generalHeader">Изображение</td><td colspan="2" class="generalHeader">Наименование конфликта</td><td>Статус</td><td class="item1Header">Идентификатор элемента</td></tr>
             <tr class="contentRow"><td colspan="2" class="contentCell"><a target="_blank" href="{{source}}"><img src="{{source}}"></a></td><td colspan="2" class="contentCell">Конфликт1</td><td>Новый</td><td class="элемент1Содержимое">Element ID: 6698696</td></tr>
             <tr class="contentRow"><td colspan="2" class="contentCell"><img src="/Images/HTML/ОВ Воздуховоды/cd000001.jpg"></td><td colspan="2" class="contentCell">Конфликт2</td><td>Новый</td><td class="элемент1Содержимое">Element ID: 6698697</td></tr>
             <tr class="contentRow"><td colspan="2" class="contentCell"><img src="../Images/HTML/Нет папки/cd000002.jpg"></td><td colspan="2" class="contentCell">Конфликт3</td><td>Новый</td><td class="элемент1Содержимое">Element ID: 6698698</td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> issues = Assert.Single(ClashReportReader.Read(report)).Issues;

        Assert.Equal(3, issues.Count);
        Assert.Equal(screenshot, issues[0].ImagePath);
        Assert.Null(issues[1].ImagePath);
        Assert.Null(issues[2].ImagePath);
    }

    [Fact]
    public void ReadsClashPointInReportMetres()
    {
        string report = Path.Combine(_directory, "point.html");
        File.WriteAllText(report, """
            <table class="mainTable">
             <tr class="headerRow"><td>Наименование конфликта</td><td>Точка конфликта</td><td>Идентификатор элемента</td></tr>
             <tr><td>Конфликт190</td><td>
              X:77.013,
              Y:-11.175,
              Z:24.395</td><td>ID объекта: 6406070</td></tr>
             <tr><td>Конфликт191</td><td></td><td>ID объекта: 6406071</td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> issues = Assert.Single(ClashReportReader.Read(report)).Issues;
        Assert.Equal((77.013, -11.175, 24.395), issues[0].PointMeters);
        Assert.Null(issues[1].PointMeters);
    }

    [Fact]
    public void InvalidOptionalCoordinatesAndScreenshotDoNotPreventImport()
    {
        string path = Path.Combine(_directory, "invalid-optional.html");
        string invalidPoint = new('9', 400);
        string rootSource = string.Join("/", Enumerable.Repeat("..", 20));
        File.WriteAllText(path, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Clash Point</td><td>Item ID</td><td>Image</td></tr>
             <tr><td>Clash 1</td><td>X:{{invalidPoint}}, Y:1, Z:2</td><td>Element ID: 101</td><td><img src="{{rootSource}}"></td></tr>
            </table>
            """);

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Null(issue.PointMeters);
        Assert.Null(issue.ImagePath);
        Assert.Equal(101, issue.FirstElement!.Id);
    }

    [Fact]
    public void RequiresMatchingRevitPathWhenReportProvidesOne()
    {
        string report = Path.Combine(_directory, "test.html");
        string linked = Path.Combine(_directory, "linked", "Model.rvt");
        string active = Path.Combine(_directory, "active", "Model.rvt");
        string escapedPath = System.Net.WebUtility.HtmlEncode(linked);
        File.WriteAllText(report, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Item ID</td><td>Path</td></tr>
             <tr><td>Linked</td><td>Element ID: 101</td><td>Report.nwd &gt; {{escapedPath}} &gt; Wall</td></tr>
             <tr><td>Unrecognized</td><td>Element ID: 101</td><td>Other model &gt; Wall</td></tr>
             <tr><td>Missing</td><td>Element ID: 101</td><td></td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> issues = Assert.Single(ClashReportReader.Read(report)).Issues;
        Assert.Equal(3, issues.Count);
        Assert.False(issues[0].FirstElement!.MatchesProject("Model", active, centralPath: null));
        Assert.True(issues[0].FirstElement!.MatchesProject("Model", active, centralPath: linked));
        Assert.False(issues[1].FirstElement!.MatchesProject("Model", active, centralPath: null));
        Assert.True(issues[2].FirstElement!.MatchesProject("Model", active, centralPath: null));
    }

    [Theory]
    [InlineData("KR", @"\\server\bim\kr.rvt", true)]
    [InlineData("KR", "RSN://server/bim/KR.rvt", true)]
    [InlineData("KR", @"\\server\bim\KR_old.rvt", false)]
    [InlineData("KR", @"\\server\bim\KR.txt", false)]
    public void MatchesProjectByCentralModelName(string sourceModel, string centralPath, bool expected) =>
        Assert.Equal(expected, new ClashElement(1, sourceModel).MatchesProject("KR_local", "local.rvt", centralPath));

    [Fact]
    public void TouchesProjectWhenEitherElementIsLocal()
    {
        var local = new ClashElement(1, "Model");
        var foreign = new ClashElement(2, "Other");
        ClashIssue Issue(ClashElement? first, ClashElement? second) =>
            new("Clash", "", ClashStatus.New, "", first, second, null);

        Assert.True(Issue(foreign, local).TouchesProject("Model", "C:\\Model.rvt", null));
        Assert.False(Issue(foreign, foreign).TouchesProject("Model", "C:\\Model.rvt", null));
        Assert.False(Issue(null, null).TouchesProject("Model", "C:\\Model.rvt", null));
    }

    [Fact]
    public void FindsTheLinkFileOfTheElementOutsideTheActiveProject()
    {
        var local = new ClashElement(1, "Model");
        var firstLink = new ClashElement(2, "LinkA");
        var secondLink = new ClashElement(3, "LinkB");
        var unrecognized = new ClashElement(4, null, HasUnrecognizedPath: true);
        ClashIssue Issue(ClashElement? first, ClashElement? second) =>
            new("Clash", "", ClashStatus.New, "", first, second, null);
        string Find(ClashIssue issue) => issue.FindLinkFile("Model", "C:\\Model.rvt", null);

        Assert.Equal("LinkA", Find(Issue(local, firstLink)));
        Assert.Equal("LinkA", Find(Issue(firstLink, local)));
        Assert.Equal("LinkA", Find(Issue(firstLink, secondLink)));
        Assert.Equal("", Find(Issue(local, local)));
        Assert.Equal("", Find(Issue(local, unrecognized)));
        Assert.Equal("", Find(Issue(null, null)));
    }

    [Fact]
    public void FindLinkElementsGroupsEveryReportElementByLinkOfTheProjectsClashes()
    {
        var local = new ClashElement(1, "Model");
        ClashIssue Issue(ClashElement? first, ClashElement? second) =>
            new("Clash", "", ClashStatus.New, "", first, second, null);
        ClashIssue[] issues =
        [
            Issue(local, new ClashElement(2, null, @"Z:\proj\AR.rvt")),
            Issue(new ClashElement(3, null, @"z:\PROJ\ar.RVT"), local),
            Issue(local, new ClashElement(2, null, @"z:/PROJ/ar.RVT")),
            Issue(local, new ClashElement(4, "KR")),
            Issue(local, new ClashElement(5, null)),
            Issue(new ClashElement(6, "OV"), new ClashElement(7, "VK")),
        ];

        ClashElement[][] links = ClashIssue.FindLinkElements(issues, "Model", "C:\\Model.rvt", null);

        Assert.Equal([[2L, 3L], [4L]], links.Select(group => group.Select(item => item.Id).ToArray()));
    }

    [Theory]
    [InlineData("Status", "Active", "Resolved")]
    [InlineData("Статус", "Активн.", "Исправлено")]
    public void MarkResolvedWritesNavisworksStatusIntoItsOwnRow(string statusHeader, string active, string resolved)
    {
        string path = Path.Combine(_directory, "status.html");
        File.WriteAllText(path, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>{{statusHeader}}</td><td>Item ID</td></tr>
             <tr><td>Clash 1</td><td>{{active}}</td><td>Element ID: 1</td></tr>
             <tr><td>Clash 2</td><td>{{active}}</td><td>Element ID: 2</td></tr>
            </table>
            """, Encoding.UTF8);

        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        ClashReportReader.WriteStatus(path, [(test, test.Issues[1])], ClashStatus.Resolved);

        IReadOnlyList<ClashIssue> reread = Assert.Single(ClashReportReader.Read(path)).Issues;
        Assert.Equal([ClashStatus.Active, ClashStatus.Resolved], reread.Select(issue => issue.Status));
        Assert.Contains($"<td>{resolved}</td>", File.ReadAllText(path));
    }

    [Fact]
    public void WriteStatusSetsActiveAndNewInSeveralRussianRowsAtOnce()
    {
        string path = Path.Combine(_directory, "russian.html");
        File.WriteAllText(path, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Статус</td><td>Item ID</td></tr>
             <tr><td>Clash 1</td><td>Создать</td><td>Element ID: 1</td></tr>
             <tr><td>Clash 2</td><td>Создать</td><td>Element ID: 2</td></tr>
             <tr><td>Clash 3</td><td>Создать</td><td>Element ID: 3</td></tr>
            </table>
            """, Encoding.UTF8);
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        (ClashTest, ClashIssue)[] rows = [(test, test.Issues[2]), (test, test.Issues[0])];
        ClashStatus[] Reread() => Assert.Single(ClashReportReader.Read(path)).Issues.Select(issue => issue.Status).ToArray();

        ClashReportReader.WriteStatus(path, rows, ClashStatus.Active);
        Assert.Equal([ClashStatus.Active, ClashStatus.New, ClashStatus.Active], Reread());

        ClashReportReader.WriteStatus(path, rows, ClashStatus.New);
        Assert.Equal([ClashStatus.New, ClashStatus.New, ClashStatus.New], Reread());
    }

    [Theory]
    [InlineData("Проверено")]
    [InlineData("Утверждено")]
    [InlineData("Исправлено")]
    public void WriteStatusLeavesAReportDecidedSinceImportUntouched(string decision)
    {
        string path = Path.Combine(_directory, "decided.html");
        string Report(string second) => $"""
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Статус</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td>Создать</td><td>Element ID: 1</td></tr>
            <tr><td>Clash 2</td><td>{second}</td><td>Element ID: 2</td></tr></table>
            """;
        File.WriteAllText(path, Report("Создать"), Encoding.UTF8);
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        File.WriteAllText(path, Report(decision), Encoding.UTF8);
        byte[] before = File.ReadAllBytes(path);

        _ = Assert.Throws<InvalidDataException>(() => ClashReportReader.WriteStatus(
            path, [(test, test.Issues[0]), (test, test.Issues[1])], ClashStatus.Active));

        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void WriteStatusReopensARowThatWasResolvedAtImport()
    {
        string path = Path.Combine(_directory, "reopen.html");
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Статус</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td>Исправлено</td><td>Element ID: 1</td></tr></table>
            """, Encoding.UTF8);
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        (ClashTest, ClashIssue)[] rows = [(test, test.Issues[0])];

        _ = Assert.Throws<InvalidDataException>(() => ClashReportReader.WriteStatus(path, rows, ClashStatus.New));
        ClashReportReader.WriteStatus(path, rows, ClashStatus.Active);

        Assert.Contains("<td>Активн.</td>", File.ReadAllText(path));
    }

    [Fact]
    public void MarkResolvedRefusesARowThatMovedSinceImport()
    {
        string path = Path.Combine(_directory, "moved.html");
        const string Header = """<tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>""";
        File.WriteAllText(path, $"""<table class="mainTable">{Header}<tr><td>Clash 1</td><td>Active</td><td>Element ID: 1</td></tr></table>""");
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        string reexported = $"""<table class="mainTable">{Header}<tr><td>Clash 9</td><td>Active</td><td>Element ID: 9</td></tr></table>""";
        File.WriteAllText(path, reexported);

        _ = Assert.Throws<InvalidDataException>(() => ClashReportReader.WriteStatus(path, [(test, test.Issues[0])], ClashStatus.Resolved));
        Assert.Equal(reexported, File.ReadAllText(path));
    }

    [Fact]
    public void StatusAfterOmittedItemCellsIsNotTrustedOrWritten()
    {
        string path = Path.Combine(_directory, "omitted.html");
        string report = """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td class="item1Header">Item ID</td><td>Status</td>
              <td class="item2Header">Item ID</td><td class="item2Header">Path</td></tr>
             <tr><td class="contentCell">Clash 1</td><td>Active</td>
              <td class="item2Content">Element ID: 2</td><td class="item2Content">Link.rvt</td></tr>
            </table>
            """;
        File.WriteAllText(path, report);

        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        ClashIssue issue = Assert.Single(test.Issues);
        Assert.Equal(ClashStatus.Unknown, issue.Status);
        Assert.False(issue.HasStatusCell);
        _ = Assert.Throws<InvalidDataException>(() => ClashReportReader.WriteStatus(path, [(test, issue)], ClashStatus.Resolved));
        Assert.Equal(report, File.ReadAllText(path));
    }

    [Fact]
    public void MarkResolvedRefusesAClashWhoseOtherSideChangedInAReExport()
    {
        string path = Path.Combine(_directory, "guid.html");
        string Report(string guid) => $"""
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td class="item1Header">Item ID</td><td class="item2Header">Item ID</td></tr>
            <tr><td>Clash 1</td><td>Active</td><td>Element ID: 1</td><td>GUID: {guid}</td></tr></table>
            """;
        File.WriteAllText(path, Report("aaa"));
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        File.WriteAllText(path, Report("bbb"));

        _ = Assert.Throws<InvalidDataException>(() => ClashReportReader.WriteStatus(path, [(test, test.Issues[0])], ClashStatus.Resolved));
        Assert.Equal(Report("bbb"), File.ReadAllText(path));
    }

    [Fact]
    public void MarkResolvedKeepsStockNavisworksColspanRowsWritable()
    {
        string path = Path.Combine(_directory, "colspan.html");
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td colspan="2">Clash Name</td><td>Status</td><td>Item ID</td></tr>
            <tr><td colspan="2">Clash 1</td><td>Active</td><td>Element ID: 1</td></tr></table>
            """);
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        Assert.True(Assert.Single(test.Issues).HasStatusCell);

        ClashReportReader.WriteStatus(path, [(test, test.Issues[0])], ClashStatus.Resolved);

        ClashIssue reread = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Equal(ClashStatus.Resolved, reread.Status);
        Assert.Equal(new ClashElement(1, null), reread.FirstElement);
    }

    [Fact]
    public void RowSpanFromAnEarlierRowMakesTheNextRowReadOnly()
    {
        string path = Path.Combine(_directory, "rowspan.html");
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td rowspan="2">Active</td><td>Element ID: 1</td></tr>
            <tr><td>Clash 2</td><td>junk</td><td>Element ID: 2</td></tr></table>
            """);

        ClashTest test = Assert.Single(ClashReportReader.Read(path));

        Assert.Equal(2, test.Issues.Count);
        Assert.All(test.Issues, issue => Assert.False(issue.HasStatusCell));
    }

    [Fact]
    public void ZeroRowSpanAndHugeColSpanDoNotMakeRowsWritableOrBlowUp()
    {
        string path = Path.Combine(_directory, "zero.html");
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td rowspan="0">Active</td><td>Element ID: 1</td></tr>
            <tr><td>Clash 2</td><td>x</td><td colspan="2147483647">Element ID: 2</td></tr></table>
            """);

        ClashTest test = Assert.Single(ClashReportReader.Read(path));

        Assert.All(test.Issues, issue => Assert.False(issue.HasStatusCell));
    }

    [Fact]
    public void MarkResolvedLeavesEveryOtherByteOfANonUtf8ReportUntouched()
    {
        string path = Path.Combine(_directory, "latin1.html");
        Encoding latin1 = Encoding.Latin1;
        string report = """
            <html><head><meta charset="iso-8859-1"></head><body><p>Café Réservé</p>
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td>Active</td><td>Element ID: 1</td></tr></table></body></html>
            """;
        File.WriteAllBytes(path, latin1.GetBytes(report));
        ClashTest test = Assert.Single(ClashReportReader.Read(path));

        ClashReportReader.WriteStatus(path, [(test, test.Issues[0])], ClashStatus.Resolved);

        Assert.Equal(report.Replace("<td>Active</td>", "<td>Resolved</td>"), latin1.GetString(File.ReadAllBytes(path)));
    }

    [Fact]
    public void MarkResolvedWritesTheCurrentStatusColumnAfterColumnsAreReordered()
    {
        string path = Path.Combine(_directory, "reordered.html");
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
            <tr><td>Clash 1</td><td>Active</td><td>Element ID: 1</td></tr></table>
            """);
        ClashTest test = Assert.Single(ClashReportReader.Read(path));
        File.WriteAllText(path, """
            <table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Item ID</td><td>Status</td></tr>
            <tr><td>Clash 1</td><td>Element ID: 1</td><td>Active</td></tr></table>
            """);

        ClashReportReader.WriteStatus(path, [(test, test.Issues[0])], ClashStatus.Resolved);

        ClashIssue reread = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Equal(ClashStatus.Resolved, reread.Status);
        Assert.Equal(new ClashElement(1, null), reread.FirstElement);
    }

    [Fact]
    public void ReadsUtf8WithoutBomRussianNavisworksReportWithCreateStatus()
    {
        string report = Path.Combine(_directory, "utf8-nobom.html");
        File.WriteAllText(report, """
            <html>
            <head>
            <META http-equiv="Content-Type" content="text/html">
            <meta http-equiv="Content-Type" content="text/html; charset=utf-8">
            </head>
            <body>
            <table class="testSummaryTable"><tr><td class="testName">АР Стены/МЕР Воздуховоды</td></tr></table>
            <table class="mainTable">
             <tr class="headerRow"><td colspan="2" class="generalHeader">Наименование конфликта</td><td class="generalHeader">Статус</td>
              <td class="item1Header">Идентификатор элемента</td><td class="item1Header">Путь</td>
              <td class="item2Header">Идентификатор элемента</td><td class="item2Header">Путь</td></tr>
             <tr class="contentRow"><td colspan="2" class="contentCell">Конфликт1</td><td class="contentCell">Создать</td>
              <td class="элемент1Содержимое"><i>ID объекта</i>: 6698696</td><td class="элемент1Содержимое">Файл &gt; AR.nwc &gt; Стены</td>
              <td class="элемент2Содержимое"><i>ID объекта</i>: 2732697</td><td class="элемент2Содержимое">Файл &gt; OV.nwc &gt; Воздуховоды</td></tr>
            </table>
            </body>
            </html>
            """, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var logger = new TestLogger();
        ClashTest test = Assert.Single(ClashReportReader.Read(report, logger));
        Assert.Equal("АР Стены/МЕР Воздуховоды", test.Name);
        ClashIssue issue = Assert.Single(test.Issues);
        Assert.Equal("Конфликт1", issue.Name);
        Assert.Equal(ClashStatus.New, issue.Status);
        Assert.Equal(new ClashElement(6698696, "AR"), issue.FirstElement);
        Assert.Equal(new ClashElement(2732697, "OV"), issue.SecondElement);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void PreservesUtf16BomOverConflictingMetaCharset()
    {
        string report = Path.Combine(_directory, "utf16.html");
        File.WriteAllText(report, """
            <html><head><meta http-equiv="Content-Type" content="text/html; charset=iso-8859-1"></head>
            <body><table class="mainTable">
             <tr class="headerRow"><td>Наименование конфликта</td><td>Статус</td><td>Идентификатор элемента</td></tr>
             <tr><td>Конфликт1</td><td>Создать</td><td>ID объекта: 101</td></tr>
            </table></body></html>
            """, Encoding.Unicode);

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(report)).Issues);
        Assert.Equal("Конфликт1", issue.Name);
        Assert.Equal(ClashStatus.New, issue.Status);
        Assert.Equal(new ClashElement(101, null), issue.FirstElement);
    }

    [Fact]
    public void PreservesUtf8BomOverConflictingMetaCharset()
    {
        string report = Path.Combine(_directory, "utf8-bom.html");
        File.WriteAllText(report, """
            <html><head><meta http-equiv="Content-Type" content="text/html; charset=iso-8859-1"></head>
            <body><table class="mainTable">
             <tr class="headerRow"><td>Наименование конфликта</td><td>Статус</td><td>Идентификатор элемента</td></tr>
             <tr><td>Конфликт1</td><td>Создать</td><td>ID объекта: 101</td></tr>
            </table></body></html>
            """, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(report)).Issues);
        Assert.Equal("Конфликт1", issue.Name);
        Assert.Equal(ClashStatus.New, issue.Status);
        Assert.Equal(new ClashElement(101, null), issue.FirstElement);
    }

    [Fact]
    public void ReloadsWhenMetaDeclaresNonUtf8EncodingWithoutBom()
    {
        string report = Path.Combine(_directory, "latin1.html");
        File.WriteAllText(report, """
            <html><head><meta http-equiv="Content-Type" content="text/html; charset=iso-8859-1"></head>
            <body><table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
             <tr><td>Café</td><td>New</td><td>Element ID: 101</td></tr>
            </table></body></html>
            """, Encoding.Latin1);

        var logger = new TestLogger();
        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(report, logger)).Issues);
        Assert.Equal("Café", issue.Name);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("encoding=iso-8859-1", StringComparison.Ordinal));
    }

    [Fact]
    public void LogsDiagnosticWarningWhenReportHasNoRecognizedClashes()
    {
        string noHeadersReport = Path.Combine(_directory, "unknown-headers.html");
        File.WriteAllText(noHeadersReport, """
            <table class="mainTable">
             <tr class="headerRow"><td>Title</td><td>Owner</td></tr>
             <tr><td>Clash 1</td><td>A</td></tr>
            </table>
            """);

        var headerLogger = new TestLogger();
        Assert.Empty(ClashReportReader.Read(noHeadersReport, headerLogger));
        var headerWarning = Assert.Single(headerLogger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(noHeadersReport, headerWarning.Message, StringComparison.Ordinal);
        Assert.Contains("sampleHeaders=title | owner", headerWarning.Message, StringComparison.Ordinal);

        string noIdsReport = Path.Combine(_directory, "no-ids.html");
        File.WriteAllText(noIdsReport, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Item ID</td></tr>
             <tr><td>Clash 1</td><td>GUID: abc-123</td></tr>
            </table>
            """);

        var idLogger = new TestLogger();
        Assert.Empty(ClashReportReader.Read(noIdsReport, idLogger));
        var idWarning = Assert.Single(idLogger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("noRevitId=1", idWarning.Message, StringComparison.Ordinal);
        Assert.Contains("sampleId=GUID: abc-123", idWarning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LogsWarningForMissingImagesAndUnknownStatuses()
    {
        string report = Path.Combine(_directory, "warnings.html");
        File.WriteAllText(report, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td><td>Image</td></tr>
             <tr><td>Clash 1</td><td>Deferred</td><td>Element ID: 101</td><td><img src="missing_files/cd000001.jpg"></td></tr>
            </table>
            """);

        var logger = new TestLogger();
        IReadOnlyList<ClashTest> tests = ClashReportReader.Read(report, logger);
        Assert.Single(tests);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("issues=1", StringComparison.Ordinal));
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("missingImages=1", warning.Message, StringComparison.Ordinal);
        Assert.Contains("missing_files/cd000001.jpg", warning.Message, StringComparison.Ordinal);
        Assert.Contains("unknownStatuses=Deferred", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LogsColumnHeadersInsteadOfGroupBannerOnTwoRowHeaders()
    {
        string missingIdReport = Path.Combine(_directory, "two-row-missing-id.html");
        File.WriteAllText(missingIdReport, """
            <table class="mainTable">
             <tr class="headerRow"><td class="item1HeaderGroup">Элемент 1</td><td class="item2HeaderGroup">Элемент 2</td></tr>
             <tr class="headerRow"><td>Наименование конфликта</td><td>Статус</td><td>Путь</td></tr>
             <tr><td>Конфликт1</td><td>Создать</td><td>Файл &gt; AR.nwc</td></tr>
            </table>
            """);

        var missingIdLogger = new TestLogger();
        Assert.Empty(ClashReportReader.Read(missingIdReport, missingIdLogger));
        var missingIdWarning = Assert.Single(missingIdLogger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("noIdCols=1", missingIdWarning.Message, StringComparison.Ordinal);
        Assert.Contains("sampleHeaders=наименование конфликта | статус | путь", missingIdWarning.Message, StringComparison.Ordinal);

        string unknownHeadersReport = Path.Combine(_directory, "two-row-unknown.html");
        File.WriteAllText(unknownHeadersReport, """
            <table class="mainTable">
             <tr class="headerRow"><td class="item1HeaderGroup">Элемент 1</td><td class="item2HeaderGroup">Элемент 2</td></tr>
             <tr class="headerRow"><td>Заголовок 1</td><td>Заголовок 2</td><td>Заголовок 3</td><td>Заголовок 4</td></tr>
             <tr><td>А</td><td>Б</td><td>В</td><td>Г</td></tr>
            </table>
            """);

        var unknownLogger = new TestLogger();
        Assert.Empty(ClashReportReader.Read(unknownHeadersReport, unknownLogger));
        var unknownWarning = Assert.Single(unknownLogger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("sampleHeaders=заголовок 1 | заголовок 2 | заголовок 3 | заголовок 4", unknownWarning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscardedGroupRowDoesNotPolluteDiagnostics()
    {
        string report = Path.Combine(_directory, "group-diagnostics.html");
        File.WriteAllText(report, """
            <table class="mainTable">
             <tr class="headerRow"><td>Image</td><td>Clash Name</td><td>Status</td><td class="item1Header">Item ID</td></tr>
             <tr class="clashGroupRow"><td><img src="group_missing.jpg"></td><td class="clashGroupCell">Group 1</td><td>GroupCustom</td><td>Element ID: 100</td></tr>
             <tr class="childRowLast"><td></td><td class="contentCell">Clash 1</td><td>Active</td><td class="item1Content">Element ID: 202</td></tr>
            </table>
            """);

        var logger = new TestLogger();
        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(report, logger)).Issues);
        Assert.Equal("Clash 1", issue.Name);
        Assert.Equal("Group 1", issue.Group);
        Assert.Equal(ClashStatus.Active, issue.Status);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void SelectsNavisworksSourceViewCaseInsensitively()
    {
        Assert.Equal("3d_navisworks", NavisworksViewSelector.Select(["{3D}", "Export_3D_Navisworks", "3d_navisworks"], name => name));
        Assert.Equal("3D_Navisworks", NavisworksViewSelector.Select(["Navisworks_View", "3D_Navisworks"], name => name));
        Assert.Equal("АР_NAVISWORKS_выгрузка", NavisworksViewSelector.Select(["{3D}", "АР_NAVISWORKS_выгрузка", "Navisworks_2"], name => name));
        // The service view is looked up before this selection and is never a source of its own copy.
        Assert.Null(NavisworksViewSelector.Select(["{3D}", "3DNavisView"], name => name));
        Assert.Null(NavisworksViewSelector.Select(Array.Empty<string>(), name => name));
    }

    [Fact]
    public void RecognizesOnlyPersonalDefaultViews()
    {
        Assert.True(NavisworksViewSelector.IsPersonalView("{3D - user}"));
        Assert.False(NavisworksViewSelector.IsPersonalView("{3D}"));
        Assert.False(NavisworksViewSelector.IsPersonalView("3D_Navisworks"));
    }

    [Fact]
    public void ComputesFocusSectionBoxFromSolidOverlapAabbOverlapClearanceOrFallback()
    {
        var wall = new Box3D(0, 0, 0, 20, 0.3, 3);
        var diagonalDuct = new Box3D(8, -2, 1.2, 12, 2.3, 1.8);
        var exactIntersection = new Box3D(9.8, 0, 1.2, 10.2, 0.3, 1.8);

        Box3D exactFocus = ClashSectionBoxMath.ComputeFocusBox(wall, diagonalDuct, exactIntersection, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(new Box3D(8.8, -1.0, 0.2, 11.2, 1.3, 2.8), exactFocus);

        Box3D aabbOverlapFocus = ClashSectionBoxMath.ComputeFocusBox(wall, diagonalDuct, solidIntersectionBox: null, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(new Box3D(7.0, -1.0, 0.2, 13.0, 1.3, 2.8), aabbOverlapFocus);

        var nearbyPipe = new Box3D(9, 1.3, 1.2, 11, 2.3, 1.8);
        Box3D clearanceFocus = ClashSectionBoxMath.ComputeFocusBox(wall, nearbyPipe, solidIntersectionBox: null, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(new Box3D(8.0, -0.7, 0.2, 12.0, 2.3, 2.8), clearanceFocus);

        var farPipe = new Box3D(9, 5.0, 1.2, 11, 6.0, 1.8);
        Box3D fallbackFar = ClashSectionBoxMath.ComputeFocusBox(wall, farPipe, solidIntersectionBox: null, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(wall.Expand(1.0), fallbackFar);

        var touching = new Box3D(20, 0, 1, 22, 0.3, 2);
        Box3D touchingFocus = ClashSectionBoxMath.ComputeFocusBox(wall, touching, solidIntersectionBox: null, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(new Box3D(19.0, -1.0, 0.0, 21.0, 1.3, 3.0), touchingFocus);

        Box3D singleElement = ClashSectionBoxMath.ComputeFocusBox(wall, secondaryBox: null, solidIntersectionBox: null, margin: 1.0, maxClearanceGap: 2.0);
        AssertBoxEqual(wall.Expand(1.0), singleElement);

        static void AssertBoxEqual(Box3D expected, Box3D actual)
        {
            Assert.Equal(expected.MinX, actual.MinX, precision: 9);
            Assert.Equal(expected.MinY, actual.MinY, precision: 9);
            Assert.Equal(expected.MinZ, actual.MinZ, precision: 9);
            Assert.Equal(expected.MaxX, actual.MaxX, precision: 9);
            Assert.Equal(expected.MaxY, actual.MaxY, precision: 9);
            Assert.Equal(expected.MaxZ, actual.MaxZ, precision: 9);
        }
    }

    [Fact]
    public void PicksClosestLinkInstanceBox()
    {
        var local = new Box3D(10, 10, 0, 12, 12, 3);
        Box3D[] farAndNear =
        [
            new Box3D(100, 100, 0, 102, 102, 3),
            new Box3D(11, 13, 0, 13, 15, 3),
            new Box3D(50, 50, 0, 52, 52, 3),
        ];
        Assert.Equal(1, ClashSectionBoxMath.PickClosestBoxIndex(local, farAndNear));

        Box3D[] withOverlap =
        [
            new Box3D(15, 10, 0, 17, 12, 3),
            new Box3D(11, 11, 1, 13, 13, 2),
        ];
        Assert.Equal(1, ClashSectionBoxMath.PickClosestBoxIndex(local, withOverlap));
        Assert.Equal(-1, ClashSectionBoxMath.PickClosestBoxIndex(local, []));
    }

    [Fact]
    public void ReadsElementNamesForBothItemsIncludingMultilineAndOmittedCells()
    {
        string russianReport = Path.Combine(_directory, "names-ru.html");
        File.WriteAllText(russianReport, """
            <table class="mainTable">
             <tr class="headerRow"><td class="generalHeader">Наименование конфликта</td><td class="generalHeader">Статус</td>
              <td class="item1Header">Идентификатор элемента</td><td class="item1Header">Элемент<br>Имя</td>
              <td class="item2Header">Идентификатор элемента</td><td class="item2Header">Элемент Имя</td></tr>
             <tr class="contentRow"><td class="contentCell">Конфликт 1</td><td class="contentCell">Активная</td>
              <td class="элемент1Содержимое">GUID: abc</td><td class="элемент1Содержимое">Стена-01</td>
              <td class="элемент2Содержимое"><i>ID объекта</i>: 202</td><td class="элемент2Содержимое">Воздуховод-02</td></tr>
             <tr class="contentRow"><td class="contentCell">Конфликт 2</td><td class="contentCell">Создать</td>
              <td class="элемент2Содержимое"><i>ID объекта</i>: 303</td><td class="элемент2Содержимое">Труба-03</td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> russianIssues = Assert.Single(ClashReportReader.Read(russianReport)).Issues;
        Assert.Collection(russianIssues, first =>
        {
            Assert.Equal("Стена-01", first.FirstElementName);
            Assert.Equal("Воздуховод-02", first.SecondElementName);
        }, second =>
        {
            Assert.Equal("", second.FirstElementName);
            Assert.Equal("Труба-03", second.SecondElementName);
        });

        string englishReport = Path.Combine(_directory, "names-en.html");
        File.WriteAllText(englishReport, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Item ID</td><td>Item Name</td><td>Item ID</td><td>Item Name</td></tr>
             <tr><td>Clash 1</td><td>Element ID: 10</td><td>Wall A</td><td>Element ID: 20</td><td>Duct B</td></tr>
            </table>
            """);

        ClashIssue englishIssue = Assert.Single(Assert.Single(ClashReportReader.Read(englishReport)).Issues);
        Assert.Equal("Wall A", englishIssue.FirstElementName);
        Assert.Equal("Duct B", englishIssue.SecondElementName);

        string noNameReport = Path.Combine(_directory, "no-names.html");
        File.WriteAllText(noNameReport, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td>Item ID</td></tr>
             <tr><td>Clash 1</td><td>Element ID: 10</td></tr>
            </table>
            """);

        ClashIssue noNameIssue = Assert.Single(Assert.Single(ClashReportReader.Read(noNameReport)).Issues);
        Assert.Equal("", noNameIssue.FirstElementName);
        Assert.Equal("", noNameIssue.SecondElementName);

        string generalNameReport = Path.Combine(_directory, "general-name.html");
        File.WriteAllText(generalNameReport, """
            <table class="mainTable">
             <tr class="headerRow"><td class="generalHeader">Наименование конфликта</td><td class="generalHeader">Имя</td><td class="item1Header">Идентификатор элемента</td></tr>
             <tr><td>Конфликт 1</td><td>Автор</td><td>Element ID: 10</td></tr>
            </table>
            """);

        ClashIssue generalNameIssue = Assert.Single(Assert.Single(ClashReportReader.Read(generalNameReport)).Issues);
        Assert.Equal("", generalNameIssue.FirstElementName);
        Assert.Equal("", generalNameIssue.SecondElementName);
    }

    [Theory]
    [InlineData("Файл > Файл > Файл > AR.nwc > 01 Этаж > Стены > Базовая стена > (отделка)BIST_t=1 > Базовая стена > BI_краска", "(отделка)BIST_t=1")]
    [InlineData("Файл > OV.rvt > <Нет уровня> > Трубы > Типы трубопроводов > Сталь > Типы трубопроводов", "Сталь")]
    [InlineData("Файл > AR.nwc > <Нет уровня> > Фундамент > Свая > Свая > Свая > Твердое тело", "Свая")]
    [InlineData("Файл > OV.nwc > Трубы > Типы\r\nтрубопроводов > Сталь\r\n  ГОСТ\u0001 > Типы трубопроводов", "Сталь ГОСТ")]
    [InlineData("Файл > AR.nwc > Стены", "")]
    [InlineData("Файл > AR.nwc >   > Тип >   ", "")]
    [InlineData("Файл > AR.nwc > > Стена > Тип > Стена >", "Тип")]
    [InlineData("Файл > AR.nwc > Стена > Сталь\u0001\vГОСТ > Стена", "СтальГОСТ")]
    public void ReadsTheRevitTypeNameBetweenTheRepeatedFamilyNodes(string sourcePath, string expected)
    {
        string path = Path.Combine(_directory, "type-name.html");
        File.WriteAllText(path, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td class="item1Header">Item ID</td><td class="item1Header">Path</td></tr>
             <tr><td>Clash 1</td><td>Element ID: 10</td><td>{{System.Net.WebUtility.HtmlEncode(sourcePath)}}</td></tr>
            </table>
            """);

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Equal(expected, issue.FirstElement?.TypeName);
    }

    private const string DefaultModel = "3240_02_03_P1_OV01_01_M3";

    [Theory]
    [InlineData("Файл > 3240_02_03_P1_OV01_01_M3.nwc > Трубы > Пример.nwc")]
    [InlineData("Файл > Файл > 3240_02_03_P1_OV01_01_M3.nwc > 01 Этаж > Трубы > Типы трубопроводов > Сталь.dwg")]
    [InlineData("File > Export.nwc > FILE > File > 3240_02_03_P1_OV01_01_M3.NWC > Pipes > Label.nwc")]
    [InlineData("Файл > Сводная.nwd > 3240_02_03_P1_OV01_01_M3.nwc > Трубы")]
    [InlineData(@"Файл > C:\Models\3240_02_03_P1_OV01_01_M3.rvt > Трубы > Пример.nwc", @"C:\Models\3240_02_03_P1_OV01_01_M3.rvt")]
    [InlineData(@"B:\01_PROJECT\01_AR\01_RVT\3240_02_03_P1_OV01_01_M3.rvt > 01 Этаж > Стены > Базовая стена > Тип > Базовая стена > Тело", @"B:\01_PROJECT\01_AR\01_RVT\3240_02_03_P1_OV01_01_M3.rvt", "3240_02_03_P1_OV01_01_M3", "Тип")]
    [InlineData("\\\\server\\A & B.rvt\n  >\n  01 Этаж > Трубы > Пример.nwc", @"\\server\A & B.rvt", "A & B")]
    [InlineData(@"B:\Models\Outer.rvt > Файл > Другая.nwc > Стены", null, "Другая")]
    [InlineData(@"Файл > Outer.nwc > B:\Models\Inner.rvt > Стены", @"B:\Models\Inner.rvt", "Inner")]
    [InlineData(@"B:\Models\3240_02_03_P1_OV01_01_M3.rvt > 01 Этаж > C:\CAD\Plan.dwg", @"B:\Models\3240_02_03_P1_OV01_01_M3.rvt")]
    [InlineData(@"C:\Host.rvt > C:\Link.rvt > Wall", @"C:\Link.rvt", "Link")]
    [InlineData("Файл > Сводная.nwd > 3240_02_03_P1_OV01_01_M3.nwc > Трубы > Сталь.dwg")]
    [InlineData(@"Файл > \01_PROJECT\AR.rvt > Стены", null, "AR")]
    [InlineData(@"Файл > C:sub\AR.rvt > Стены", null, "AR")]
    [InlineData("Файл > AR.nwc > 01 Этаж > Базовая стена > Тип1 > Базовая стена > AR.nwc", null, "AR", "Тип1")]
    public void ReadsModelFileAndPathFromItemPath(string sourcePath, string? revitPath = null, string model = DefaultModel, string typeName = "")
    {
        string path = Path.Combine(_directory, "file-node.html");
        string encodedPath = System.Net.WebUtility.HtmlEncode(sourcePath);
        File.WriteAllText(path, $$"""
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td class="item1Header">Item ID</td><td class="item1Header">Path</td></tr>
             <tr><td>Clash 1</td><td>Element ID: 10</td><td>{{encodedPath}}</td></tr>
            </table>
            """);

        ClashIssue issue = Assert.Single(Assert.Single(ClashReportReader.Read(path)).Issues);
        Assert.Equal(new ClashElement(10, model, revitPath, TypeName: typeName), issue.FirstElement);
    }

    [Fact]
    public void KeepsModelNameWhenPathContainsNestedRfaFamilyNode()
    {
        string path = Path.Combine(_directory, "rfa-path.html");
        File.WriteAllText(path, """
            <table class="mainTable">
             <tr class="headerRow"><td>Clash Name</td><td class="item1Header">Item ID</td><td class="item1Header">Path</td>
              <td class="item2Header">Item ID</td><td class="item2Header">Path</td></tr>
             <tr><td>Clash 1</td><td>Element ID: 10</td><td>Model.nwd &gt; C:\Models\Link.rvt &gt; Valve.rfa</td>
              <td>Element ID: 20</td><td>Model.nwd &gt; Link_OV.nwc &gt; Pipes &gt; Valve.rfa &gt; Type</td></tr>
             <tr><td>Clash 2</td><td>Element ID: 30</td><td>Valve.rfa &gt; Type</td>
              <td>Element ID: 40</td><td>Model.nwd &gt; Link_OV.nwc &gt; Pipes</td></tr>
            </table>
            """);

        IReadOnlyList<ClashIssue> issues = Assert.Single(ClashReportReader.Read(path)).Issues;
        Assert.Equal(2, issues.Count);
        Assert.Equal(new ClashElement(10, "Link", @"C:\Models\Link.rvt"), issues[0].FirstElement);
        Assert.Equal(new ClashElement(20, "Link_OV"), issues[0].SecondElement);
        Assert.Equal("Link_OV", issues[0].FindLinkFile("Link", @"C:\Models\Link.rvt", null));
        Assert.Equal(new ClashElement(30, null, null, HasUnrecognizedPath: true), issues[1].FirstElement);
    }

    [Fact]
    public void ComputesClosestBridgeAcrossAllAxesAndIntersectionTolerance()
    {
        var first = new Box3D(0, 10, 20, 2, 12, 22);
        var second = new Box3D(5, 3, 25, 7, 6, 28);

        Assert.Equal(new Box3D(2, 6, 22, 5, 10, 25), first.ClosestBridge(second));
        Assert.Equal(new Box3D(2, 6, 22, 5, 10, 25), second.ClosestBridge(first));

        var gapFirst = new Box3D(0, 0, 0, 1, 2, 2);
        var gapSecond = new Box3D(1.005, 0.5, 0.5, 2, 1.5, 1.5);
        Assert.Null(gapFirst.TryIntersect(gapSecond, tolerance: 0.001));
        Box3D? withinTolerance = gapFirst.TryIntersect(gapSecond, tolerance: 0.01);
        Assert.NotNull(withinTolerance);
        Assert.Equal(1.0025, withinTolerance.Value.MinX, precision: 6);
        Assert.Equal(1.0025, withinTolerance.Value.MaxX, precision: 6);
        Assert.Equal(0.5, withinTolerance.Value.MinY, precision: 6);
        Assert.Equal(1.5, withinTolerance.Value.MaxY, precision: 6);
    }

    [Fact]
    public void MatchesIssuesByMissingLinkPathOrModelName()
    {
        var local = new ClashElement(1, "Model", @"C:\Proj\Model.rvt");
        var missingByPath = new ClashElement(2, "AR", @"Z:\Missing\AR.rvt");
        var sameNameDifferentPath = new ClashElement(3, "AR", @"Z:\Loaded\AR.rvt");
        var missingByName = new ClashElement(4, "KR");
        var unrecognized = new ClashElement(5, null, HasUnrecognizedPath: true);

        HashSet<string> keys = ClashIssue.LinkKeys([new ClashElement(99, "AR", "z:/missing/ar.rvt"), new ClashElement(98, "kr")]);

        ClashIssue Issue(ClashElement? first, ClashElement? second) =>
            new("Clash", "", ClashStatus.New, "", first, second, null);

        Assert.True(Issue(local, missingByPath).UsesAnyLink(keys, "Model", @"C:\Proj\Model.rvt", null));
        Assert.True(Issue(missingByName, local).UsesAnyLink(keys, "Model", @"C:\Proj\Model.rvt", null));
        Assert.False(Issue(local, sameNameDifferentPath).UsesAnyLink(keys, "Model", @"C:\Proj\Model.rvt", null));
        Assert.False(Issue(local, local).UsesAnyLink(keys, "Model", @"C:\Proj\Model.rvt", null));
        Assert.False(Issue(local, unrecognized).UsesAnyLink(keys, "Model", @"C:\Proj\Model.rvt", null));
    }

    [Fact]
    public void HostPathFromACopyIsForgottenOnlyWhenNoReportPathIsTheHost()
    {
        ClashIssue Issue(ClashElement first, ClashElement second) =>
            new("Clash", "", ClashStatus.New, "", first, second, null);
        var copy = new ClashElement(1, "Model", @"D:\published\Model.rvt");
        var link = new ClashElement(2, "AR", @"D:\published\AR.rvt");
        ClashTest[] tests = [new("T", [Issue(copy, link)])];

        ClashIssue read = ClashIssue.ResolveHostPaths(tests, "Model", @"C:\Proj\Model.rvt", null)[0].Issues[0];
        Assert.Null(read.FirstElement!.RevitPath);
        Assert.Equal(link, read.SecondElement);

        var host = new ClashElement(3, "Model", @"C:\Proj\Model.rvt");
        ClashTest[] exact = [new("T", [Issue(copy, link), Issue(host, link)])];
        Assert.Equal(copy, ClashIssue.ResolveHostPaths(exact, "Model", @"C:\Proj\Model.rvt", null)[0].Issues[0].FirstElement);

        // Another spelling of the open model is replaced once, so later checks compare equal strings.
        ClashTest[] spelled = [new("T", [Issue(new(4, "Model", "c:/proj/MODEL.rvt"), link)])];
        ClashIssue own = ClashIssue.ResolveHostPaths(spelled, "Model", @"C:\Proj\Model.rvt", null)[0].Issues[0];
        Assert.Equal(@"C:\Proj\Model.rvt", own.FirstElement!.RevitPath);
    }

    [Fact]
    public void MatchesLinkTakesAFullPathStrictlyAndOtherwiseTheName()
    {
        var withRevitPath = new ClashElement(10, "AR", @"B:\01_PROJECT\AR\AR.rvt");
        var byNameOnly = new ClashElement(11, "AR");
        var unrecognized = new ClashElement(12, "AR", HasUnrecognizedPath: true);

        Assert.True(withRevitPath.MatchesLink("AR", @"B:\01_PROJECT\AR\AR.rvt", null));
        Assert.True(withRevitPath.MatchesLink("Title", "B:/01_project/ar/AR.rvt", null));
        Assert.True(withRevitPath.MatchesLink("Title", @"C:\temp\Other.rvt", @"B:\01_PROJECT\AR\AR.rvt"));
        Assert.False(withRevitPath.MatchesLink("AR", @"\\other\Share\01_PROJECT\AR\AR.rvt", null));
        Assert.False(withRevitPath.MatchesLink("OtherTitle", @"C:\temp\Other.rvt", null, typeName: "AR.rvt"));
        Assert.True(byNameOnly.MatchesLink("OtherTitle", @"C:\temp\Other.rvt", null, typeName: "AR.rvt"));
        Assert.False(withRevitPath.MatchesLink("KR", @"C:\Proj\KR.rvt", null, typeName: "KR.rvt"));
        Assert.False(unrecognized.MatchesLink("AR", @"B:\01_PROJECT\AR\AR.rvt", null, typeName: "AR.rvt"));
        // A path that is not on a disk binds nothing, so the name counts, as when the link is loaded.
        Assert.True(new ClashElement(14, "AR", @"\01_PROJECT\AR.rvt").MatchesLink("AR", @"C:\Proj\AR.rvt", null));
        Assert.False(new ClashElement(13, null).MatchesLink("AR", @"C:\Proj\AR.rvt", null, typeName: "AR.rvt"));
    }

    [Fact]
    public void NotifiesOnlyWhenIsLinkMissingChanges()
    {
        var issue = new ClashIssue("Clash", "", ClashStatus.New, "", null, null, null);
        var changed = new List<string?>();
        issue.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        issue.IsLinkMissing = false;
        issue.IsLinkMissing = true;
        issue.IsLinkMissing = true;
        issue.IsLinkMissing = false;

        Assert.Equal([nameof(ClashIssue.IsLinkMissing), nameof(ClashIssue.IsLinkMissing)], changed);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private sealed class TestLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public Action? OnLog { get; init; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
            OnLog?.Invoke();
        }
    }
}

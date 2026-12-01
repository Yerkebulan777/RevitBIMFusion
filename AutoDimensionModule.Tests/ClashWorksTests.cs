using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashWorksTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("clashworks-").FullName;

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
    public void SavesResolutionAcrossInstancesAndSeparatesSameNamedReports()
    {
        string directory = Path.Combine(_directory, "state");
        string firstReport = Path.Combine(_directory, "first", "test.html");
        string secondReport = Path.Combine(_directory, "second", "test.html");
        var history = new ClashHistory(firstReport, directory);
        history.MarkResolved("first");

        var reopened = new ClashHistory(firstReport, directory);
        reopened.MarkResolved("second");
        reopened.MarkResolved("first");

        Assert.Equal(["first", "second"], history.Read().OrderBy(key => key, StringComparer.Ordinal));
        Assert.Empty(new ClashHistory(secondReport, directory).Read());
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}

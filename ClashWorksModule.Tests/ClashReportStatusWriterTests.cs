using ClashWorksModule.Core;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashReportStatusWriterTests
{
    [Fact]
    public async Task WritesEachStatusAndHandsEveryOutcomeBackOnce()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), ("C1", "Создать"), ("C2", "Создать"));
        ClashTest test = ClashReportReader.Read(path)[0];
        var resolved = new ClashStatusWrite(ClashStatus.Resolved, [(test, test.Issues[0])]);
        var activated = new ClashStatusWrite(ClashStatus.Active, [(test, test.Issues[1])]);
        var empty = new ClashStatusWrite(ClashStatus.New, []);
        var logger = new TestLogger();
        using var window = new WindowThread();
        var writer = new ClashReportStatusWriter(window.Hold, logger);
        IReadOnlyList<ClashStatusWrite>? outcomes = null;
        int completions = 0;

        Task saving = writer.SaveAsync(path, [resolved, activated, empty], results => { outcomes = results; completions++; });

        // Nothing reaches the window before its thread takes what was posted.
        window.WaitForPost();
        Assert.Null(outcomes);
        Assert.False(saving.IsCompleted);

        window.RunPost();
        await saving;

        Assert.Equal(1, completions);
        Assert.Equal([resolved, activated, empty], outcomes);
        Assert.Empty(logger.Levels);
        IReadOnlyList<ClashIssue> reread = Assert.Single(ClashReportReader.Read(path)).Issues;
        Assert.Equal(ClashStatus.Resolved, reread[0].Status);
        Assert.Equal(ClashStatus.Active, reread[1].Status);
    }

    [Fact]
    public async Task ChangedReportKeepsItsRowsAndTheNextStatusIsStillWritten()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), ("C1", "Создать"), ("C2", "Создать"));
        ClashTest test = ClashReportReader.Read(path)[0];
        // The first clash's row is rewritten after the import, so its identity matches no row any more.
        File.WriteAllText(path, File.ReadAllText(path).Replace("<td>C1</td>", "<td>C1 changed</td>"));
        var resolved = new ClashStatusWrite(ClashStatus.Resolved, [(test, test.Issues[0])]);
        var activated = new ClashStatusWrite(ClashStatus.Active, [(test, test.Issues[1])]);
        var logger = new TestLogger();
        using var window = new WindowThread();
        var writer = new ClashReportStatusWriter(window.Hold, logger);
        IReadOnlyList<ClashStatusWrite>? outcomes = null;

        Task saving = writer.SaveAsync(path, [resolved, activated], results => outcomes = results);
        window.WaitForPost();
        window.RunPost();
        await saving;

        Assert.Equal(ClashStatusWriteFailure.ReportChanged, outcomes![0].Failure);
        Assert.Null(outcomes[1].Failure);
        Assert.Equal([LogLevel.Warning], logger.Levels);
        IReadOnlyList<ClashIssue> reread = Assert.Single(ClashReportReader.Read(path)).Issues;
        Assert.Equal(ClashStatus.New, reread[0].Status);
        Assert.Equal(ClashStatus.Active, reread[1].Status);
    }

    [Fact]
    public async Task ReportHeldByAnotherProgramIsReportedOnce()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), ("C1", "Создать"));
        ClashTest test = ClashReportReader.Read(path)[0];
        // Another program holds the lock every writer takes before it replaces the report.
        using var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var resolved = new ClashStatusWrite(ClashStatus.Resolved, [(test, test.Issues[0])]);
        var logger = new TestLogger();
        using var window = new WindowThread();
        var writer = new ClashReportStatusWriter(window.Hold, logger);
        IReadOnlyList<ClashStatusWrite>? outcomes = null;

        Task saving = writer.SaveAsync(path, [resolved], results => outcomes = results);
        window.WaitForPost();
        window.RunPost();
        await saving;

        Assert.Equal(ClashStatusWriteFailure.WriteFailed, Assert.Single(outcomes!).Failure);
        Assert.Equal([LogLevel.Error], logger.Levels);
        ClashIssue reread = Assert.Single(ClashReportReader.Read(path)[0].Issues);
        Assert.Equal(ClashStatus.New, reread.Status);
    }

    // The window thread of the tests: it keeps what is posted until the test runs it.
    private sealed class WindowThread : IDisposable
    {
        private readonly ManualResetEventSlim _posted = new();
        private Action? _held;

        public void Hold(Action action)
        {
            _held = action;
            _posted.Set();
        }

        public void WaitForPost() => _ = _posted.Wait(TimeSpan.FromSeconds(10));

        public void RunPost() => _held!();

        public void Dispose() => _posted.Dispose();
    }

    private static string WriteReport(string directory, params (string Name, string Status)[] rows)
    {
        string path = Path.Combine(directory, "report.html");
        string rowsHtml = string.Join("\n", rows.Select(row =>
            $"""
                <tr>
                  <td>{row.Name}</td>
                  <td>{row.Status}</td>
                  <td class="item1Content">Идентификатор элемента: 10</td>
                  <td class="item1Content">C:\Model.rvt</td>
                  <td class="item2Content">Идентификатор элемента: 101</td>
                  <td class="item2Content">C:\OV.rvt</td>
                </tr>
            """));
        File.WriteAllText(path,
            $"""
            <html>
            <body>
              <table class="testSummaryTable"><tr><td class="testName">Test1</td></tr></table>
              <table class="mainTable">
                <tr class="headerRow">
                  <td>Имя конфликта</td>
                  <td>Статус</td>
                  <td class="item1Header">ID объекта</td>
                  <td class="item1Header">Путь</td>
                  <td class="item2Header">ID объекта</td>
                  <td class="item2Header">Путь</td>
                </tr>
                {rowsHtml}
              </table>
            </body>
            </html>
            """);
        return path;
    }
}

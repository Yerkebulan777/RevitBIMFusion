using AutoDimensionModule.Core;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionAnalysisReportWriteTests
{
    [Fact]
    public void LockedReportReturnsFailureAndPreservesExistingContent()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "analysis.md");
        File.WriteAllText(path, "previous report");
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(DimensionAnalysisReport.TryWriteReport(path, "model — plan", 100, [], NullLogger.Instance));
        }

        Assert.Equal("previous report", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void SaveFailureReturnsFailureWithoutLeavingTemporaryReport()
    {
        using var temp = new TempDirectory();
        string path = temp.Create();
        Assert.False(DimensionAnalysisReport.TryWriteReport(path, "model — plan", 100, [], NullLogger.Instance));
        Assert.True(Directory.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void SuccessfulWriteUpdatesOneViewAndKeepsOtherViews()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "analysis.md");
        Assert.True(DimensionAnalysisReport.TryWriteReport(path, "model — plan", 100, [], NullLogger.Instance));
        Assert.True(DimensionAnalysisReport.TryWriteReport(path, "model — other", 100, [], NullLogger.Instance));
        Assert.True(DimensionAnalysisReport.TryWriteReport(path, "model — plan", 50, [], NullLogger.Instance));

        MarkdownDocument report = MarkdownDocument.Load(path);
        Assert.Equal(2, report.Sections.Count);
        Assert.Contains("масштаб 1:50", report.Sections[0].Value);
        Assert.False(File.Exists(path + ".tmp"));
    }
}

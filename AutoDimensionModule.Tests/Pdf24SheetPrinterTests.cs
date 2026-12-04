using Autodesk.Revit.DB;
using DrawingExportModule.Processors;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging.Abstractions;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class Pdf24SheetPrinterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AlbumUsesTheReadyAttemptAndItsMetadata(bool firstBecomesReady)
    {
        using TempDirectory temp = new();
        string basePath = Path.Combine(temp.Create(), "sheet-1.pdf");
        string retryPath = Path.ChangeExtension(basePath, "retry.pdf");
        string titleBlockPath = Path.Combine(Path.GetDirectoryName(basePath)!, "sheet-1-tb.pdf");
        string titleBlockRetryPath = Path.ChangeExtension(titleBlockPath, "retry.pdf");
        List<string> actions = [];
        var printer = new Pdf24SheetPrinter(NullLogger.Instance, outputTimeoutMs: 0);

        PdfAlbumSheet? result = printer.Print("1", basePath, SubmitBase, Collect,
            (Select: () => actions.Add("select color"), Submit: SubmitTitleBlock));

        Assert.NotNull(result);
        Assert.Equal(firstBecomesReady ? basePath : retryPath, result.SourcePath);
        Assert.Equal(titleBlockRetryPath, result.OverlayPath);
        Assert.Equal(firstBecomesReady ? 1728 : 864, result.OverlayOffsetXPt);
        Assert.Equal(864, result.OverlayOffsetYPt);
        Assert.Equal(["base", "retry", "collect", "select color", "title block", "title block retry"], actions);

        SheetPrintOutcome SubmitBase(string path)
        {
            if (path == basePath)
            {
                actions.Add("base");
                return new SheetPrintOutcome(true, [new ElementId(1)], (1, 2));
            }

            Assert.Equal(retryPath, path);
            actions.Add("retry");
            File.WriteAllText(firstBecomesReady ? basePath : retryPath, "ready");
            // A failed resubmission must still accept the first file if it arrives late.
            return new SheetPrintOutcome(!firstBecomesReady, [new ElementId(2)], (2, 2));
        }

        PdfAlbumSheet Collect(string path, SheetPrintOutcome outcome)
        {
            actions.Add("collect");
            Assert.Equal(new ElementId(firstBecomesReady ? 1 : 2), Assert.Single(outcome.HiddenIds));
            return new PdfAlbumSheet("1", "Sheet", path, []);
        }

        SheetPrintOutcome SubmitTitleBlock(string path)
        {
            if (path == titleBlockPath)
            {
                actions.Add("title block");
                return new SheetPrintOutcome(true, [], (4, 4));
            }

            Assert.Equal(titleBlockRetryPath, path);
            actions.Add("title block retry");
            File.WriteAllText(path, "ready");
            return new SheetPrintOutcome(true, [], (3, 3));
        }
    }

    [Fact]
    public void ColorSheetNeedsOnlyTheBasePass()
    {
        using TempDirectory temp = new();
        string basePath = Path.Combine(temp.Create(), "sheet-1.pdf");
        var printer = new Pdf24SheetPrinter(NullLogger.Instance, outputTimeoutMs: 0);

        PdfAlbumSheet? result = printer.Print("1", basePath, path =>
        {
            Assert.Equal(basePath, path);
            File.WriteAllText(path, "ready");
            return new SheetPrintOutcome(true, []);
        }, (path, _) => new PdfAlbumSheet("1", "Sheet", path, []), titleBlock: null);

        Assert.NotNull(result);
        Assert.Equal(basePath, result.SourcePath);
        Assert.Null(result.OverlayPath);
    }

    [Fact]
    public void MissingTitleBlockOutputNeverCompletesTheSheet()
    {
        using TempDirectory temp = new();
        string basePath = Path.Combine(temp.Create(), "sheet-1.pdf");
        int selects = 0;
        List<string> attempts = [];
        var printer = new Pdf24SheetPrinter(NullLogger.Instance, outputTimeoutMs: 0);

        Assert.Throws<IOException>(() => printer.Print("1", basePath, path =>
        {
            File.WriteAllText(path, "ready");
            return new SheetPrintOutcome(true, []);
        }, (path, _) => new PdfAlbumSheet("1", "Sheet", path, []),
        (Select: () => selects++, Submit: path =>
        {
            attempts.Add(Path.GetFileName(path));
            return new SheetPrintOutcome(true, []);
        })));

        Assert.Equal(1, selects);
        Assert.Equal(["sheet-1-tb.pdf", "sheet-1-tb.retry.pdf"], attempts);
    }
}

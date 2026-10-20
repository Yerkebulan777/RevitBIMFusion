using DrawingExportModule.Services;
using Microsoft.Extensions.Logging.Abstractions;
using RevitUtils.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SheetExportServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstFailureStopsBatchAndPreservesSuccessfulCount(bool throws)
    {
        var service = new SheetExportService(NullLogger<SheetExportService>.Instance);
        SheetModel[] sheets = [Sheet(1), Sheet(2), Sheet(3)];
        var visited = new List<string>();

        SheetExportBatchResult result = service.ExportSheets(sheets, sheet =>
        {
            visited.Add(sheet.SheetNumber);
            if (sheet.SheetNumber == "2" && throws)
            {
                throw new InvalidOperationException("driver failed");
            }
            return sheet.SheetNumber != "2";
        });

        Assert.Equal(["1", "2"], visited);
        Assert.Equal(3, result.TotalCount);
        Assert.Equal(1, result.SuccessCount);
        Assert.Equal(throws ? "Sheet '2': driver failed" : "Sheet '2': export failed", result.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void CompleteBatchHasNoError(int count)
    {
        var service = new SheetExportService(NullLogger<SheetExportService>.Instance);
        SheetModel[] sheets = [.. Enumerable.Range(1, count).Select(Sheet)];

        SheetExportBatchResult result = service.ExportSheets(sheets, static _ => true);

        Assert.Equal(count, result.TotalCount);
        Assert.Equal(count, result.SuccessCount);
        Assert.Null(result.Error);
    }

    private static SheetModel Sheet(int id) => new(new ElementId(id))
    {
        SheetNumber = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        SheetName = "Plan",
        OrganizationGroupName = "Plans",
    };
}

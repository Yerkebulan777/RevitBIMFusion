using RevitUtils.Helpers;
using System.Text;
using Xunit;

namespace RevitUtils.Tests.Helpers;

public class SheetExportValidationTests
{
    [Fact]
    public void AppendMissingSheetNameError_adds_sheet_number_context()
    {
        StringBuilder errors = new();

        SheetExportValidation.AppendMissingSheetNameError(errors, "A-101");

        string message = errors.ToString();
        Assert.Contains("A-101", message);
        Assert.Contains("SheetName", message);
    }

    [Fact]
    public void HasRequiredSheetName_reports_empty_sheet_name_as_error()
    {
        StringBuilder errors = new();

        bool isValid = SheetExportValidation.HasRequiredSheetName("A-102", " ", errors);

        Assert.False(isValid);
        Assert.Contains("A-102", errors.ToString());
        Assert.Contains("SheetName", errors.ToString());
    }
}

using System.Text;

namespace RevitUtils.Helpers;

public static class SheetExportValidation
{
    public static bool HasRequiredSheetName(string sheetNumber, string? sheetName, StringBuilder errors)
    {
        if (!string.IsNullOrWhiteSpace(sheetName))
        {
            return true;
        }

        AppendMissingSheetNameError(errors, sheetNumber);
        return false;
    }

    public static void AppendMissingSheetNameError(StringBuilder errors, string sheetNumber)
    {
        if (errors == null)
        {
            throw new ArgumentNullException(nameof(errors));
        }

        string sheetContext = string.IsNullOrWhiteSpace(sheetNumber) ? "<unknown sheet number>" : sheetNumber;
        _ = errors.AppendLine($"Sheet '{sheetContext}' has empty SheetName.");
    }
}

namespace ClashWorksModule.Core;

internal static class ClashReportModel
{
    // An unsaved model has no path and is never recognized.
    public static bool IsSamePath(string? reportPath, string? activePath) =>
        !string.IsNullOrEmpty(reportPath) && string.Equals(reportPath, activePath, StringComparison.OrdinalIgnoreCase);
}

using CommonUtils.Helpers;
using DrawingExportModule.Core;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

/// <summary>ExportResult + предупреждения связей → те же поля, что Worker пишет в ResultFile.</summary>
public static class ResultFileMapper
{
    public static ResultFile FromExport(ExportResult result, string revitFilePath, IReadOnlyList<string> linkWarnings)
    {
        if (result.IsSuccess)
        {
            return ResultFile.Done(result.OutputPath, FormatLinkWarning(revitFilePath, linkWarnings));
        }

        return ResultFile.Failed(ErrorFormatter.WithFilePath(revitFilePath, result.Message));
    }

    private static string? FormatLinkWarning(string revitFilePath, IReadOnlyList<string> linkWarnings) =>
        linkWarnings.Count == 0 ? null : ErrorFormatter.WithFilePath(revitFilePath, string.Join("; ", linkWarnings));
}

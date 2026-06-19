using Autodesk.Revit.UI;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

/// <summary>Чистая трансформация ResultFile в (Revit Result, UI message).</summary>
public static class ResultMapper
{
    /// <summary>Маппит ResultFile в Revit Result и UI message. Трансформация total — не бросает.</summary>
    public static (Result RevitResult, string Message) ToRevitResult(ResultFile resultFile)
    {
        return resultFile.Status switch
        {
            ResultStatus.Done => (Result.Succeeded, $"Done: {resultFile.OutputFiles.Count} outputs."),
            ResultStatus.Cancelled => (Result.Cancelled, $"Cancelled: {resultFile.ErrorMessage}"),
            _ => (Result.Failed, $"Failed: {resultFile.ErrorMessage}"),
        };
    }
}

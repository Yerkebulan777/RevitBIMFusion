using Autodesk.Revit.UI;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

/// <summary>
/// Pure transformation from <see cref="ResultFile"/> to the (Revit Result, UI message)
/// pair that <see cref="IExternalCommand"/> implementations must return.
/// </summary>
public static class ResultMapper
{
    /// <summary>
    /// Maps the result of a BIM command to a Revit <see cref="Result"/> code and a
    /// human-readable UI message. The transformation is total — it does not throw.
    /// </summary>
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

using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public sealed class CommandResult
{
    public Result Result { get; set; } = Result.Succeeded;

    public string Message { get; set; } = string.Empty;
}

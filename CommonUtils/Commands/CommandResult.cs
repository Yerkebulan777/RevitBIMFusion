using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public readonly record struct CommandResult(Result Result, string Message = "")
{
    public static CommandResult Succeeded() => new(Result.Succeeded);
    public static CommandResult Failed(string message) => new(Result.Failed, message);
    public static CommandResult Cancelled(string message = "") => new(Result.Cancelled, message);
}

using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        ExportModuleCommand command = new();
        message = string.Empty;
        Result result = command.Execute(context.CommandData, ref message, context.Elements);
        return result;
    }
}

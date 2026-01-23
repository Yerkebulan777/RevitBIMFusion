using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : ICommandHandler
{
    public void Execute(CommandContext context, CommandResult result)
    {
        ExportModuleCommand command = new();
        string localMessage = result.Message ?? string.Empty;
        result.Result = command.Execute(context.CommandData, ref localMessage, context.Elements);
        result.Message = localMessage;
    }
}

using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : ICommandHandler
{
    public CommandResult Execute(CommandContext context)
    {
        ExportModuleCommand command = new();
        string localMessage = string.Empty;
        Result result = command.Execute(context.CommandData, ref localMessage, context.Elements);
        return new CommandResult(result, localMessage);
    }
}

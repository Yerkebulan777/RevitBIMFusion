using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : ICommandHandler
{
    public const string CommandName = nameof(ExportModuleCommandHandler);
    string ICommandHandler.CommandName => CommandName;

    public void Execute(CommandContext context)
    {
        ExportModuleCommand command = new();
        string localMessage = context.Message ?? string.Empty;
        context.Result = command.Execute(context.CommandData, ref localMessage, context.Elements);
        context.Message = localMessage;
    }
}

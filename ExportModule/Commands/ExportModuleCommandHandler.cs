using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : ICommandHandler<ExportModuleCommandHandler>
{
    public static string CommandName => nameof(ExportModuleCommandHandler);

    public void Execute(CommandContext context)
    {
        ExportModuleCommand command = new();
        string localMessage = context.Message ?? string.Empty;
        context.Result = command.Execute(context.CommandData, ref localMessage, context.Elements);
        context.Message = localMessage;
    }
}

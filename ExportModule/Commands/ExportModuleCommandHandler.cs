using Autodesk.Revit.UI;
using CommonUtils.Commands;

namespace ExportModule.Commands;

[RevitCommand(RevitCommandIds.ExportModule)]
public sealed class ExportModuleCommandHandler : IRevitCommandHandler
{
    public Result Execute(RevitCommandContext context)
    {
        ExportModuleCommand command = new();
        string localMessage = context.Message ?? string.Empty;
        Result result = command.Execute(context.CommandData, ref localMessage, context.Elements);
        context.Message = localMessage;
        return result;
    }
}

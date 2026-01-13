#nullable enable
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public interface ICommandHandler
{
    void Execute(CommandContext context);
}

public interface ICommandHandler<TSelf> : ICommandHandler where TSelf : ICommandHandler<TSelf>
{
    static abstract string CommandName { get; }
}

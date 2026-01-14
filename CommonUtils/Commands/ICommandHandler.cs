#nullable enable
namespace CommonUtils.Commands;

public interface ICommandHandler
{
    string CommandName { get; }
    void Execute(CommandContext context);
}

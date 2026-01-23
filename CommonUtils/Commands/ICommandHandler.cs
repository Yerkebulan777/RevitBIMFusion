namespace CommonUtils.Commands;

public interface ICommandHandler
{
    void Execute(CommandContext context, CommandResult result);
}

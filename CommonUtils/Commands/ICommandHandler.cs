namespace CommonUtils.Commands;

public interface ICommandHandler
{
    CommandResult Execute(CommandContext context);
}

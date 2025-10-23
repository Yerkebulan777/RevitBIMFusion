namespace CommonUtils.Commands;

public sealed record CommandDescriptor(string CommandId, Type HandlerType);

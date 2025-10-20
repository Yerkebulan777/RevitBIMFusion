using System;

namespace CommonUtils.Commands;

public sealed record RevitCommandDescriptor(string CommandId, Type HandlerType);

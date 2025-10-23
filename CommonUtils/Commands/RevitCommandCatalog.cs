using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class RevitCommandCatalog : IRevitCommandCatalog
{
    private readonly IReadOnlyDictionary<string, CommandDescriptor> _descriptors;

    public RevitCommandCatalog(IEnumerable<CommandDescriptor> descriptors, ILogger<RevitCommandCatalog> logger)
    {
        if (logger is null)
        {
            throw new ArgumentNullException(nameof(logger));
        }

        Dictionary<string, CommandDescriptor> map = [];

        foreach (CommandDescriptor descriptor in descriptors ?? Array.Empty<CommandDescriptor>())
        {
            if (string.IsNullOrWhiteSpace(descriptor.CommandId))
            {
                logger.LogWarning("Empty id for handler {HandlerType}.", descriptor.HandlerType);
                continue;
            }

            if (map.ContainsKey(descriptor.CommandId))
            {
                CommandDescriptor existing = map[descriptor.CommandId];
                throw new InvalidOperationException($"Duplicate command id '{descriptor.CommandId}' detected for handlers '{existing.HandlerType.FullName}' and '{descriptor.HandlerType.FullName}'.");
            }
            map.Add(descriptor.CommandId, descriptor);
        }

        _descriptors = map;
    }

    public bool TryGetDescriptor(string commandId, out CommandDescriptor descriptor)
    {
        return _descriptors.TryGetValue(commandId, out descriptor);
    }

    public IEnumerable<CommandDescriptor> GetDescriptors()
    {
        return _descriptors.Values;
    }

}
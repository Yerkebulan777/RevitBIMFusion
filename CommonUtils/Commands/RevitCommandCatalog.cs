using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class RevitCommandCatalog : IRevitCommandCatalog
{
    private readonly IReadOnlyDictionary<string, RevitCommandDescriptor> _descriptors;

    public RevitCommandCatalog(IEnumerable<RevitCommandDescriptor> descriptors, ILogger<RevitCommandCatalog> logger)
    {
        if (logger is null)
        {
            throw new ArgumentNullException(nameof(logger));
        }

        Dictionary<string, RevitCommandDescriptor> map = [];

        foreach (RevitCommandDescriptor descriptor in descriptors ?? Array.Empty<RevitCommandDescriptor>())
        {
            if (string.IsNullOrWhiteSpace(descriptor.CommandId))
            {
                logger.LogWarning("Empty id for handler {HandlerType}.", descriptor.HandlerType);
                continue;
            }

            if (map.ContainsKey(descriptor.CommandId))
            {
                RevitCommandDescriptor existing = map[descriptor.CommandId];
                throw new InvalidOperationException($"Duplicate command id '{descriptor.CommandId}' detected for handlers '{existing.HandlerType.FullName}' and '{descriptor.HandlerType.FullName}'.");
            }
            map.Add(descriptor.CommandId, descriptor);
        }

        _descriptors = map;
    }

    public bool TryGetDescriptor(string commandId, out RevitCommandDescriptor descriptor)
    {
        return _descriptors.TryGetValue(commandId, out descriptor);
    }

    public IEnumerable<RevitCommandDescriptor> GetDescriptors()
    {
        return _descriptors.Values;
    }

}

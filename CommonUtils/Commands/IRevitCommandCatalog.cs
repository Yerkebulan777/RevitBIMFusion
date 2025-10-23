namespace CommonUtils.Commands;

public interface IRevitCommandCatalog
{
    bool TryGetDescriptor(string commandId, out CommandDescriptor descriptor);

    IEnumerable<CommandDescriptor> GetDescriptors();
}

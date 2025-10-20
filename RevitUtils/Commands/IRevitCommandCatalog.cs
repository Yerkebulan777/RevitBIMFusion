using System.Collections.Generic;

namespace CommonUtils.Commands;

public interface IRevitCommandCatalog
{
    bool TryGetDescriptor(string commandId, out RevitCommandDescriptor descriptor);

    IEnumerable<RevitCommandDescriptor> GetDescriptors();
}

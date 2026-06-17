using Autodesk.Revit.UI;
using CommonUtils.Hosting;

namespace RevitUtils.Commands;

public static class ExternalCommandExtensions
{
    public static CommandContext CreateContext(this ExternalCommandData externalCommandData) => CommandContext.Create(externalCommandData);

    public static THandler ResolveHandler<THandler>(this ExternalCommandData _) where THandler : class, ICommandHandler => ServiceProviderHost.GetRequiredService<THandler>();
}

using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using SiteLayout.Commands;
using RevitBIMFusion.Infrastructure.Hosting;

namespace RevitBIMFusion.Commands.Dispatched;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class SiteLayoutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => nameof(SiteLayoutHandler);

    protected override IServiceProvider GetServiceProvider() => ServiceProviderHost.Services;
}

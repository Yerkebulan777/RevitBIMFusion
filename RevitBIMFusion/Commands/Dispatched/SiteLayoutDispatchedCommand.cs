using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using RevitBIMFusion.Infrastructure.Hosting;
using SiteLayout.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class SiteLayoutDispatchedCommand : DispatchedRevitCommand<SiteLayoutHandler>
{
    protected override IServiceProvider GetServiceProvider() => ServiceProviderHost.Services;
}

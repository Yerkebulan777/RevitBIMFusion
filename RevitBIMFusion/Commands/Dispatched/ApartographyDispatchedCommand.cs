using Apartography.Commands;
using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using RevitBIMFusion.Infrastructure.Hosting;

namespace RevitBIMFusion.Commands.Dispatched;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ApartographyDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => nameof(ApartographyHandler);

    protected override IServiceProvider GetServiceProvider() => ServiceProviderHost.Services;
}

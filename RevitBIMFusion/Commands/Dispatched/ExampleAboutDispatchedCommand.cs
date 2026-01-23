using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExampleModule.Commands;
using RevitBIMFusion.Infrastructure.Hosting;

namespace RevitBIMFusion.Commands.Dispatched;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => nameof(AboutCommandHandler);

    protected override IServiceProvider GetServiceProvider() => ServiceProviderHost.Services;
}

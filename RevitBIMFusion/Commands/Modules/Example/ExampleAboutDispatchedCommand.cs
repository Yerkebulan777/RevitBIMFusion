using Autodesk.Revit.Attributes;
using ExampleModule;
using RevitBIMFusion.Commands.Infrastructure;

namespace RevitBIMFusion.Commands.Modules.Example;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => ExampleModule.ExampleModule.AboutCommandName;
}

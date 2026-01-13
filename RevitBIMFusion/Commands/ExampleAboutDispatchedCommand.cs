using Autodesk.Revit.Attributes;
using ExampleModule;

namespace RevitBIMFusion.Commands;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => ExampleCommandNames.About;
}

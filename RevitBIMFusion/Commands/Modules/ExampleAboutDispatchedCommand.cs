using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using CommonUtils.Commands;
using ExampleModule.Commands;

namespace RevitBIMFusion.Commands.Modules;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => AboutCommandHandler.CommandName;
}

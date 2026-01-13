using Autodesk.Revit.Attributes;
using CommonUtils.Commands;

namespace RevitBIMFusion.Commands.Modules;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => CommandNames.ExampleAbout;
}

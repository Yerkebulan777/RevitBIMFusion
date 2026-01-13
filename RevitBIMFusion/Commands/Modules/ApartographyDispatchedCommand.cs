using Apartography.Commands;
using Autodesk.Revit.Attributes;
using CommonUtils.Commands;

namespace RevitBIMFusion.Commands.Modules;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ApartographyDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => ApartographyHandler.CommandName;
}

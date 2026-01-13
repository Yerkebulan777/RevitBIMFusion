using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using CommonUtils.Commands;
using Apartography.Commands;

namespace RevitBIMFusion.Commands.Modules;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ApartographyDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => ApartographyHandler.CommandName;
}

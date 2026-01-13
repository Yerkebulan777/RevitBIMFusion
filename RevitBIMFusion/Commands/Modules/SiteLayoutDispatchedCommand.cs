using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using CommonUtils.Commands;
using SiteLayout.Commands;

namespace RevitBIMFusion.Commands.Modules;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class SiteLayoutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => SiteLayoutHandler.CommandName;
}

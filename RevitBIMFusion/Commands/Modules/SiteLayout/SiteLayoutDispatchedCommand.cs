using Autodesk.Revit.Attributes;
using CommonUtils.Commands;


namespace RevitBIMFusion.Commands.Modules.SiteLayout;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class SiteLayoutDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => CommandNames.SiteLayout;
}

using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;

namespace SiteLayout.Commands;

[Transaction(TransactionMode.Manual)]
public class SiteLayoutCommand : ExternalCommand
{
    public override void Execute()
    {
        TaskDialog.Show("SiteLayout", "SiteLayout command executed!");
    }
}

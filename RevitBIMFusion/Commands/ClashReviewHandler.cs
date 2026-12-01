using Autodesk.Revit.UI;
using ClashWorksModule.Ui;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

public sealed class ClashReviewHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        using DockablePane pane = commandData.Application.GetDockablePane(ClashReviewPane.PaneId);
        if (!pane.IsShown())
        {
            pane.Show();
        }

        message = "";
        return Result.Succeeded;
    }
}

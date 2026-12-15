using Autodesk.Revit.UI;
using ClashWorksModule.Ui;
using RevitUtils.Commands;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

public sealed class ClashReviewHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (ClashReviewWindow.ActivateExisting())
        {
            message = "";
            return Result.Succeeded;
        }

        var window = new ClashReviewWindow(commandData.Application);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        // Modeless: ShowDialog would keep this command active, and Revit runs the window's external events only while no command is.
        window.Show();

        message = "";
        return Result.Succeeded;
    }
}

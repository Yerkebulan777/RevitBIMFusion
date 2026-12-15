using Autodesk.Revit.UI;
using ClashWorksModule.Ui;
using RevitUtils.Commands;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

public sealed class ClashReviewHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        var window = new ClashReviewWindow();
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        window.ShowDialog();

        message = "";
        return Result.Succeeded;
    }
}

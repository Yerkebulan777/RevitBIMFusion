using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace RevitUtils.UI;

[Obsolete("Use RevitUtils.UI.RevitDialogHandler instead.", false)]
public static class RevitDialogHanding
{
    public const int IDOK = RevitDialogHandler.IdOk;
    public const int IDCANCEL = RevitDialogHandler.IdCancel;
    public const int IDYES = RevitDialogHandler.IdYes;
    public const int IDNO = RevitDialogHandler.IdNo;
    public const int IDCLOSE = RevitDialogHandler.IdClose;

    public static string HandleDialogShowingEvent(object? sender, DialogBoxShowingEventArgs args)
    {
        return RevitDialogHandler.HandleDialogShowingEvent(sender, args);
    }

    public static string WithDialogBoxShowingHandler(UIApplication uiapp, Func<string> action)
    {
        return RevitDialogHandler.WithDialogBoxShowingHandler(uiapp, action);
    }
}

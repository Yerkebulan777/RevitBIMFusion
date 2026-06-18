using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using System.Text;

namespace RevitUtils.Failures;

public static class RevitDialogHandler
{
    public const int IdOk = 1;
    public const int IdCancel = 2;
    public const int IdYes = 6;
    public const int IdNo = 7;
    public const int IdClose = 8;

    public static string HandleDialogShowingEvent(object? sender, DialogBoxShowingEventArgs args)
    {
        int dialogResult = IdOk;
        StringBuilder messageBuilder = new();
        try
        {
            string dialogId = args.DialogId;

            _ = messageBuilder.AppendLine($"DialogId: {dialogId}");

            if (args is TaskDialogShowingEventArgs taskEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + taskEventArgs.Message);

                if (taskEventArgs.DialogId == "TaskDialog_Missing_Third_Party_Updater")
                {
                    dialogResult = 1001;
                }
                if (taskEventArgs.DialogId == "TaskDialog_Location_Position_Changed")
                {
                    dialogResult = 1002;
                }
            }
            else if (args is MessageBoxShowingEventArgs messageEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + messageEventArgs.Message);
                _ = messageBuilder.AppendLine("\tDialogType: " + messageEventArgs.DialogType);
            }

            if (args.OverrideResult(dialogResult))
            {
                _ = messageBuilder.AppendLine("Send key: " + dialogResult);
            }
        }
        catch (Exception ex)
        {
            _ = messageBuilder.AppendLine("Caught exception in dialog event handler!");
            _ = messageBuilder.AppendLine("SendExceptionAsync message: " + ex.Message);
        }

        return messageBuilder.ToString();
    }

    public static string WithDialogBoxShowingHandler(UIApplication uiapp, Func<string> action)
    {
        string result = string.Empty;

        void dialogShowingEventHandler(object? sender, DialogBoxShowingEventArgs e)
        {
            string output = HandleDialogShowingEvent(sender, e);

            if (!string.IsNullOrWhiteSpace(output))
            {
                result += "\n DialogEventHandler: " + output;
            }
        }

        uiapp.DialogBoxShowing += dialogShowingEventHandler;

        try
        {
            result = action();
        }
        finally
        {
            uiapp.DialogBoxShowing -= dialogShowingEventHandler;
        }

        return result;
    }
}

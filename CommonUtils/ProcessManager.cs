using CommonUtils.UI;
using System.Windows;

namespace CommonUtils;

[Obsolete("Use CommonUtils.UI.WindowFocusManager instead.", false)]
public static class ProcessManager
{
    public static bool SetActivateWindow()
    {
        return WindowFocusManager.SetActivateWindow();
    }

    public static IntPtr GetActivateWindow()
    {
        return WindowFocusManager.GetActivateWindow();
    }

    public static void SetOwnerWindow(this Window window)
    {
        WindowFocusManager.SetOwnerWindow(window);
    }
}

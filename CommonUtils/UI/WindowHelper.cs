using System.Windows;

namespace CommonUtils.UI;


public static class WindowHelper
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

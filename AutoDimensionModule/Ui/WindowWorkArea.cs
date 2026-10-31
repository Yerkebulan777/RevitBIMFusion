using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AutoDimensionModule.Ui;

internal static class WindowWorkArea
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint MoveWithoutResizeOrActivation = 0x0015;

    internal static void Fit(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        IntPtr monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        window.MaxHeight = Math.Max(window.MinHeight, (info.Work.Bottom - info.Work.Top) / VisualTreeHelper.GetDpi(window).DpiScaleY);
        window.UpdateLayout();
        if (!GetWindowRect(handle, out Rect bounds))
        {
            return;
        }

        int maxTop = Math.Max(info.Work.Top, info.Work.Bottom - (bounds.Bottom - bounds.Top));
        int top = Math.Max(info.Work.Top, Math.Min(bounds.Top, maxTop));
        if (top != bounds.Top)
        {
            _ = SetWindowPos(handle, IntPtr.Zero, bounds.Left, top, 0, 0, MoveWithoutResizeOrActivation);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}

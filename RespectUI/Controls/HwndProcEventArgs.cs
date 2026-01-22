namespace RespectUI.Controls;

public sealed class HwndProcEventArgs : EventArgs
{
    public HwndProcEventArgs(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, bool isMouseOverHeaderContent)
    {
        Hwnd = hwnd;
        Message = message;
        WParam = wParam;
        LParam = lParam;
        IsMouseOverHeaderContent = isMouseOverHeaderContent;
    }

    public IntPtr Hwnd { get; }
    public int Message { get; }
    public IntPtr WParam { get; }
    public IntPtr LParam { get; }
    public bool IsMouseOverHeaderContent { get; }

    public bool Handled { get; set; }
    public IntPtr? ReturnValue { get; set; }
}


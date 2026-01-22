namespace RespectUI.Controls;

public static class UiElementExtensions
{
    public static bool IsMouseOverElement(this UIElement element, IntPtr lParam)
    {
        int x = unchecked((short)(lParam.ToInt32() & 0xFFFF));
        int y = unchecked((short)((lParam.ToInt32() >> 16) & 0xFFFF));
        Point screenPoint = new(x, y);
        Point relativePoint = element.PointFromScreen(screenPoint);

        return new Rect(new Size(element.RenderSize.Width, element.RenderSize.Height)).Contains(relativePoint);
    }
}


namespace ClashWorksModule.Core;

internal enum ClashFocusMode
{
    LocalElement,
    ClashZone,
}

internal static class ClashFocusModes
{
    // Repeating the same clash alternates element -> clash zone -> element; any other clash starts at the element.
    public static ClashFocusMode Next(bool sameClash, ClashFocusMode last) =>
        sameClash && last == ClashFocusMode.LocalElement ? ClashFocusMode.ClashZone : ClashFocusMode.LocalElement;
}

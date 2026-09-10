namespace RevitUtils.Failures;

internal sealed record DialogButtonInfo(IntPtr Handle, int ControlId, string Text, bool IsEnabled, bool IsVisible);

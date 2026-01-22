// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialogResult.cs
// Copied to Framework project: 2026-01-20

namespace RespectUI.Controls;

/// <summary>
/// Specifies identifiers to indicate the return value of a <see cref="ContentDialog"/>.
/// </summary>
public enum ContentDialogResult
{
    /// <summary>
    /// No button was tapped.
    /// </summary>
    None,

    /// <summary>
    /// The primary button was tapped by the user.
    /// </summary>
    Primary,

    /// <summary>
    /// The secondary button was tapped by the user.
    /// </summary>
    Secondary,
}


// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ControlAppearance.cs
// Copied to Framework project: 2026-01-20

namespace RespectUI.Controls;

/// <summary>
/// Types of the available color accents of the controls.
/// </summary>
public enum ControlAppearance
{
    /// <summary>
    /// Control color according to the current theme accent.
    /// </summary>
    Primary,

    /// <summary>
    /// Control color according to the current theme element.
    /// </summary>
    Secondary,

    /// <summary>
    /// Blue color theme.
    /// </summary>
    Info,

    /// <summary>
    /// Dark color theme.
    /// </summary>
    Dark,

    /// <summary>
    /// Light color theme.
    /// </summary>
    Light,

    /// <summary>
    /// Red color theme.
    /// </summary>
    Danger,

    /// <summary>
    /// Green color theme.
    /// </summary>
    Success,

    /// <summary>
    /// Orange color theme.
    /// </summary>
    Caution,

    /// <summary>
    /// Transparent color theme.
    /// </summary>
    Transparent,
}


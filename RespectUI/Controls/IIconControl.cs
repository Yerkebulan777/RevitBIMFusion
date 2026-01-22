// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/IIconControl.cs
// Copied to Framework project: 2026-01-20

namespace RespectUI.Controls;

/// <summary>
/// Control that allows you to set an icon in it with an <see cref="Icon"/>.
/// </summary>
public interface IIconControl
{
    /// <summary>
    /// Gets or sets displayed <see cref="IconElement"/>.
    /// </summary>
    IconElement? Icon { get; set; }
}


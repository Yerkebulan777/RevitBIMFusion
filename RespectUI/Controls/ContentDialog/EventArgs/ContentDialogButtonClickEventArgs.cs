// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/EventArgs/ContentDialogButtonClickEventArgs.cs
// Copied to Framework project: 2026-01-20

using System.Windows;

namespace RespectUI.Controls;

public class ContentDialogButtonClickEventArgs : RoutedEventArgs
{
    public ContentDialogButtonClickEventArgs(RoutedEvent routedEvent, object source)
        : base(routedEvent, source) { }

    public required ContentDialogButton Button { get; init; }
}


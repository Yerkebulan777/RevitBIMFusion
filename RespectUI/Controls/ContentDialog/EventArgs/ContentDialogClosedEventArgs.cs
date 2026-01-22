// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/EventArgs/ContentDialogClosedEventArgs.cs
// Copied to Framework project: 2026-01-20

using System.Windows;

namespace RespectUI.Controls;

public class ContentDialogClosedEventArgs : RoutedEventArgs
{
    public ContentDialogClosedEventArgs(RoutedEvent routedEvent, object source)
        : base(routedEvent, source) { }

    public required ContentDialogResult Result { get; init; }
}


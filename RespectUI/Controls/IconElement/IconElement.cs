// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/IconElement/IconElement.cs
// Copied to Framework project: 2026-01-20

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace RespectUI.Controls;

/// <summary>
/// Represents the base class for an icon UI element.
/// </summary>
public abstract class IconElement : FrameworkElement
{
    static IconElement()
    {
        FocusableProperty.OverrideMetadata(typeof(IconElement), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(
            typeof(IconElement),
            new FrameworkPropertyMetadata(false)
        );
    }

    /// <summary>Identifies the <see cref="Foreground"/> dependency property.</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(IconElement),
        new FrameworkPropertyMetadata(
            SystemColors.ControlTextBrush,
            FrameworkPropertyMetadataOptions.Inherits,
            static (d, args) => ((IconElement)d).OnForegroundChanged(args)
        )
    );

    /// <inheritdoc cref="Control.Foreground"/>
    [Bindable(true)]
    [Category("Appearance")]
    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override int VisualChildrenCount => 1;

    private Grid? _layoutRoot;

    protected abstract UIElement InitializeChildren();

    protected virtual void OnForegroundChanged(DependencyPropertyChangedEventArgs args) { }

    private void EnsureLayoutRoot()
    {
        if (_layoutRoot != null)
        {
            return;
        }

        _layoutRoot = new Grid { Background = Brushes.Transparent, SnapsToDevicePixels = true };

        _ = _layoutRoot.Children.Add(InitializeChildren());

        AddVisualChild(_layoutRoot);
    }

    protected override Visual GetVisualChild(int index)
    {
        if (index != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "IconElement should have only 1 child");
        }

        EnsureLayoutRoot();
        return _layoutRoot!;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureLayoutRoot();

        _layoutRoot!.Measure(availableSize);
        return _layoutRoot.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureLayoutRoot();

        _layoutRoot!.Arrange(new Rect(default, finalSize));
        return finalSize;
    }

    /// <summary>
    /// Coerces the value of an Icon dependency property.
    /// Simplified for Framework project (no IconSourceElement support).
    /// </summary>
    public static object? Coerce(DependencyObject _, object? baseValue)
    {
         if (baseValue is null) return null;
         if (baseValue is IconElement) return baseValue;
         // If we don't support IconSourceElement, just return baseValue or null.
         // Original code threw exception if not IconElement or IconSourceElement.
         // Here we assume if it's not IconElement, it might be acceptable if someone passed something else but property is typed IconElement so...
         // Actually, let's just return baseValue and let the type system handle it or error out if invalid.
         return baseValue;
    }
}


// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialog.FocusBehavior.cs
// Copied to Framework project: 2026-01-20

using System.Windows.Media.Media3D;
using WinButton = System.Windows.Controls.Button;

namespace RespectUI.Controls;

public partial class ContentDialog
{
    private bool _suppressFocusRestore;

    public bool IsFocusInsideDialog()
    {
        return Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } && (Dispatcher.CheckAccess()
            ? IsFocusInsideDialogCore(Keyboard.FocusedElement)
            : throw new InvalidOperationException("IsFocusInsideDialog can only be called from the UI thread."));
    }

    protected override void OnPreviewLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        if (_suppressFocusRestore)
        {
            return;
        }

        // Window.GetWindow(this) might be null if not loaded or if used differently
        Window window = Window.GetWindow(this);
        if (e.NewFocus == null || window is not { IsActive: true })
        {
            return;
        }

        if (!IsFocusInsideDialogCore(e.NewFocus) && IsLoaded)
        {
            e.Handled = true;

            _suppressFocusRestore = true;

            _ = Dispatcher.BeginInvoke(
                () =>
                {
                    _ = e.OldFocus is { } old && IsFocusInsideDialogCore(old) ? e.OldFocus.Focus() : Focus();

                    _suppressFocusRestore = false;
                },
                DispatcherPriority.Input
            );
        }
    }

    private bool IsFocusInsideDialogCore(IInputElement? element)
    {
        if (element is not DependencyObject focused)
        {
            return false;
        }

        DependencyObject? current = focused;

        while (current != null)
        {
            if (ReferenceEquals(current, this))
            {
                return true;
            }

            current = GetParent(current);
        }

        return false;
    }

    private static DependencyObject? GetParent(DependencyObject element)
    {
        return VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element);
    }

    protected virtual void SetInitialFocus()
    {
        DependencyObject? content = Content as DependencyObject;

        Control? firstFocusable = FindDescendant<Control>(content, IsSafelyFocusable);
        if (firstFocusable is not null)
        {
            _ = firstFocusable.Focus();
            return;
        }

        if (FocusBuiltInButton())
        {
            return;
        }

        WinButton? templateDefault = FindDescendant<WinButton>(
            this,
            b => b is { IsDefault: true } && IsSafelyFocusable(b)
        );

        if (templateDefault is not null)
        {
            _ = templateDefault.Focus();
            return;
        }

        SetCurrentValue(FocusableProperty, true);
        _ = Focus();
    }

    private bool FocusBuiltInButton()
    {
        List<WinButton> safelyButtons = [];

        if (GetTemplateChild("PrimaryButton") is WinButton primaryBtn && IsSafelyFocusable(primaryBtn))
        {
            safelyButtons.Add(primaryBtn);
        }

        if (GetTemplateChild("CloseButton") is WinButton closeBtn && IsSafelyFocusable(closeBtn))
        {
            safelyButtons.Add(closeBtn);
        }

        if (GetTemplateChild("SecondaryButton") is WinButton secondaryBtn && IsSafelyFocusable(secondaryBtn))
        {
            safelyButtons.Add(secondaryBtn);
        }

        foreach (WinButton btn in safelyButtons)
        {
            if (btn.IsDefault)
            {
                _ = btn.Focus();
                return true;
            }
        }

        if (safelyButtons.Count > 0)
        {
            _ = safelyButtons[0].Focus();
            return true;
        }

        return false;
    }

    private static T? FindDescendant<T>(DependencyObject? root, Predicate<T> predicate)
        where T : DependencyObject
    {
        if (root == null)
        {
            return null;
        }

        try
        {
            if (root is Visual or Visual3D)
            {
                int childrenCount = VisualTreeHelper.GetChildrenCount(root);

                for (int i = 0; i < childrenCount; i++)
                {
                    DependencyObject child = VisualTreeHelper.GetChild(root, i);

                    if (child is T t && predicate(t))
                    {
                        return t;
                    }

                    T? found = FindDescendant(child, predicate);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            }

            foreach (object? logicalChild in LogicalTreeHelper.GetChildren(root))
            {
                if (logicalChild is not DependencyObject child)
                {
                    continue;
                }

                if (child is T t && predicate(t))
                {
                    return t;
                }

                T? found = FindDescendant(child, predicate);
                if (found is not null)
                {
                    return found;
                }
            }
        }
        catch
        {
            // defensive
        }

        return null;
    }

    private static bool IsSafelyFocusable(DependencyObject? dp)
    {
        switch (dp)
        {
            case not (UIElement or ContentElement or UIElement3D):
            case UIElement ue when !ue.Focusable || !ue.IsVisible || !ue.IsEnabled:
            case Control { IsTabStop: false }:
            case ContentElement { Focusable: false }:
            case UIElement3D { Focusable: false }:
            case Button { Appearance: ControlAppearance.Danger or ControlAppearance.Caution }:
                return false;
        }

        return true;
    }
}


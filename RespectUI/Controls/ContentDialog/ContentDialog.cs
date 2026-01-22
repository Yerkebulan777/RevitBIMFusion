// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialog.cs
// Copied to Framework project: 2026-01-20

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using RespectUI.AutomationPeers;
using CommunityToolkit.Mvvm.Input;

namespace RespectUI.Controls;

/// <summary>
/// Dialogue displayed inside the application covering its internals, displaying some content.
/// </summary>
public partial class ContentDialog : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(object),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty TitleTemplateProperty = DependencyProperty.Register(
        nameof(TitleTemplate),
        typeof(DataTemplate),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty DialogWidthProperty = DependencyProperty.Register(
        nameof(DialogWidth),
        typeof(double),
        typeof(ContentDialog),
        new PropertyMetadata(double.PositiveInfinity)
    );

    public static readonly DependencyProperty DialogHeightProperty = DependencyProperty.Register(
        nameof(DialogHeight),
        typeof(double),
        typeof(ContentDialog),
        new PropertyMetadata(double.PositiveInfinity)
    );

    public static readonly DependencyProperty DialogMaxWidthProperty = DependencyProperty.Register(
        nameof(DialogMaxWidth),
        typeof(double),
        typeof(ContentDialog),
        new PropertyMetadata(double.PositiveInfinity)
    );

    public static readonly DependencyProperty DialogMaxHeightProperty = DependencyProperty.Register(
        nameof(DialogMaxHeight),
        typeof(double),
        typeof(ContentDialog),
        new PropertyMetadata(double.PositiveInfinity)
    );

    public static readonly DependencyProperty DialogMarginProperty = DependencyProperty.Register(
        nameof(DialogMargin),
        typeof(Thickness),
        typeof(ContentDialog)
    );

    public static readonly DependencyProperty PrimaryButtonTextProperty = DependencyProperty.Register(
        nameof(PrimaryButtonText),
        typeof(string),
        typeof(ContentDialog),
        new PropertyMetadata(string.Empty)
    );

    public static readonly DependencyProperty SecondaryButtonTextProperty = DependencyProperty.Register(
        nameof(SecondaryButtonText),
        typeof(string),
        typeof(ContentDialog),
        new PropertyMetadata(string.Empty)
    );

    public static readonly DependencyProperty CloseButtonTextProperty = DependencyProperty.Register(
        nameof(CloseButtonText),
        typeof(string),
        typeof(ContentDialog),
        new PropertyMetadata("Close")
    );

    public static readonly DependencyProperty PrimaryButtonIconProperty = DependencyProperty.Register(
        nameof(PrimaryButtonIcon),
        typeof(IconElement),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty SecondaryButtonIconProperty = DependencyProperty.Register(
        nameof(SecondaryButtonIcon),
        typeof(IconElement),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty CloseButtonIconProperty = DependencyProperty.Register(
        nameof(CloseButtonIcon),
        typeof(IconElement),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty IsPrimaryButtonEnabledProperty = DependencyProperty.Register(
        nameof(IsPrimaryButtonEnabled),
        typeof(bool),
        typeof(ContentDialog),
        new PropertyMetadata(true)
    );

    public static readonly DependencyProperty IsSecondaryButtonEnabledProperty = DependencyProperty.Register(
        nameof(IsSecondaryButtonEnabled),
        typeof(bool),
        typeof(ContentDialog),
        new PropertyMetadata(true)
    );

    public static readonly DependencyProperty PrimaryButtonAppearanceProperty = DependencyProperty.Register(
        nameof(PrimaryButtonAppearance),
        typeof(ControlAppearance),
        typeof(ContentDialog),
        new PropertyMetadata(ControlAppearance.Primary)
    );

    public static readonly DependencyProperty SecondaryButtonAppearanceProperty = DependencyProperty.Register(
        nameof(SecondaryButtonAppearance),
        typeof(ControlAppearance),
        typeof(ContentDialog),
        new PropertyMetadata(ControlAppearance.Secondary)
    );

    public static readonly DependencyProperty CloseButtonAppearanceProperty = DependencyProperty.Register(
        nameof(CloseButtonAppearance),
        typeof(ControlAppearance),
        typeof(ContentDialog),
        new PropertyMetadata(ControlAppearance.Secondary)
    );

    public static readonly DependencyProperty DefaultButtonProperty = DependencyProperty.Register(
        nameof(DefaultButton),
        typeof(ContentDialogButton),
        typeof(ContentDialog),
        new PropertyMetadata(ContentDialogButton.Primary)
    );

    public static readonly DependencyProperty IsFooterVisibleProperty = DependencyProperty.Register(
        nameof(IsFooterVisible),
        typeof(bool),
        typeof(ContentDialog),
        new PropertyMetadata(true)
    );

    public static readonly DependencyProperty TemplateButtonCommandProperty = DependencyProperty.Register(
        nameof(TemplateButtonCommand),
        typeof(IRelayCommand),
        typeof(ContentDialog),
        new PropertyMetadata(null)
    );

    private static readonly DependencyPropertyKey IsLegacyHostPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(IsLegacyHost),
            typeof(bool),
            typeof(ContentDialog),
            new PropertyMetadata(true)
        );

    public static readonly DependencyProperty IsLegacyHostProperty =
        IsLegacyHostPropertyKey.DependencyProperty;

    public static readonly RoutedEvent OpenedEvent = EventManager.RegisterRoutedEvent(
        nameof(Opened),
        RoutingStrategy.Bubble,
        typeof(TypedEventHandler<ContentDialog, RoutedEventArgs>),
        typeof(ContentDialog)
    );

    public static readonly RoutedEvent ClosingEvent = EventManager.RegisterRoutedEvent(
        nameof(Closing),
        RoutingStrategy.Bubble,
        typeof(TypedEventHandler<ContentDialog, ContentDialogClosingEventArgs>),
        typeof(ContentDialog)
    );

    public static readonly RoutedEvent ClosedEvent = EventManager.RegisterRoutedEvent(
        nameof(Closed),
        RoutingStrategy.Bubble,
        typeof(TypedEventHandler<ContentDialog, ContentDialogClosedEventArgs>),
        typeof(ContentDialog)
    );

    public static readonly RoutedEvent ButtonClickedEvent = EventManager.RegisterRoutedEvent(
        nameof(ButtonClicked),
        RoutingStrategy.Bubble,
        typeof(TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs>),
        typeof(ContentDialog)
    );

    public object? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public DataTemplate? TitleTemplate
    {
        get => (DataTemplate?) GetValue(TitleTemplateProperty);
        set => SetValue(TitleTemplateProperty, value);
    }

    public double DialogWidth
    {
        get => (double) GetValue(DialogWidthProperty);
        set => SetValue(DialogWidthProperty, value);
    }

    public double DialogHeight
    {
        get => (double) GetValue(DialogHeightProperty);
        set => SetValue(DialogHeightProperty, value);
    }

    public double DialogMaxWidth
    {
        get => (double) GetValue(DialogMaxWidthProperty);
        set => SetValue(DialogMaxWidthProperty, value);
    }

    public double DialogMaxHeight
    {
        get => (double) GetValue(DialogMaxHeightProperty);
        set => SetValue(DialogMaxHeightProperty, value);
    }

    public Thickness DialogMargin
    {
        get => (Thickness) GetValue(DialogMarginProperty);
        set => SetValue(DialogMarginProperty, value);
    }

    public string PrimaryButtonText
    {
        get => (string) GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    public string SecondaryButtonText
    {
        get => (string) GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    public string CloseButtonText
    {
        get => (string) GetValue(CloseButtonTextProperty);
        set => SetValue(CloseButtonTextProperty, value);
    }

    public IconElement? PrimaryButtonIcon
    {
        get => (IconElement?) GetValue(PrimaryButtonIconProperty);
        set => SetValue(PrimaryButtonIconProperty, value);
    }

    public IconElement? SecondaryButtonIcon
    {
        get => (IconElement?) GetValue(SecondaryButtonIconProperty);
        set => SetValue(SecondaryButtonIconProperty, value);
    }

    public IconElement? CloseButtonIcon
    {
        get => (IconElement?) GetValue(CloseButtonIconProperty);
        set => SetValue(CloseButtonIconProperty, value);
    }

    public bool IsPrimaryButtonEnabled
    {
        get => (bool) GetValue(IsPrimaryButtonEnabledProperty);
        set => SetValue(IsPrimaryButtonEnabledProperty, value);
    }

    public bool IsSecondaryButtonEnabled
    {
        get => (bool) GetValue(IsSecondaryButtonEnabledProperty);
        set => SetValue(IsSecondaryButtonEnabledProperty, value);
    }

    public ControlAppearance PrimaryButtonAppearance
    {
        get => (ControlAppearance) GetValue(PrimaryButtonAppearanceProperty);
        set => SetValue(PrimaryButtonAppearanceProperty, value);
    }

    public ControlAppearance SecondaryButtonAppearance
    {
        get => (ControlAppearance) GetValue(SecondaryButtonAppearanceProperty);
        set => SetValue(SecondaryButtonAppearanceProperty, value);
    }

    public ControlAppearance CloseButtonAppearance
    {
        get => (ControlAppearance) GetValue(CloseButtonAppearanceProperty);
        set => SetValue(CloseButtonAppearanceProperty, value);
    }

    public ContentDialogButton DefaultButton
    {
        get => (ContentDialogButton) GetValue(DefaultButtonProperty);
        set => SetValue(DefaultButtonProperty, value);
    }

    public bool IsFooterVisible
    {
        get => (bool) GetValue(IsFooterVisibleProperty);
        set => SetValue(IsFooterVisibleProperty, value);
    }

    public IRelayCommand TemplateButtonCommand => (IRelayCommand) GetValue(TemplateButtonCommandProperty);

    public event TypedEventHandler<ContentDialog, RoutedEventArgs> Opened
    {
        add => AddHandler(OpenedEvent, value);
        remove => RemoveHandler(OpenedEvent, value);
    }

    public event TypedEventHandler<ContentDialog, ContentDialogClosingEventArgs> Closing
    {
        add => AddHandler(ClosingEvent, value);
        remove => RemoveHandler(ClosingEvent, value);
    }

    public event TypedEventHandler<ContentDialog, ContentDialogClosedEventArgs> Closed
    {
        add => AddHandler(ClosedEvent, value);
        remove => RemoveHandler(ClosedEvent, value);
    }

    public event TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs> ButtonClicked
    {
        add => AddHandler(ButtonClickedEvent, value);
        remove => RemoveHandler(ButtonClickedEvent, value);
    }

    public bool IsLegacyHost => (bool) GetValue(IsLegacyHostProperty);

    public ContentDialog()
    {
        SetValue(TemplateButtonCommandProperty, new RelayCommand<ContentDialogButton>(OnButtonClick));

        RegisterRuntimeEventHandlers();
    }

    public ContentDialog(ContentPresenter? dialogHost)
    {
        if (dialogHost is not null)
        {
            SetLegacyDialogHost(dialogHost);
        }
        else
        {
            Window? activeWindow = null;

            try
            {
                Application? app = Application.Current;
                if (app != null)
                {
                    activeWindow =
                        app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
                }
            }
            catch
            {
                // ignore
            }

            // NOTE: Win32.Utilities.TryGetWindowFromForegroundHwnd() removed as we don't have it in Framework.
            // activeWindow ??= Win32.Utilities.TryGetWindowFromForegroundHwnd();
            if (activeWindow != null)
            {
                var hostEx = ContentDialogHost.GetForWindow(activeWindow);
                if (hostEx is not null)
                {
                    DialogHostEx = hostEx;
                }
                else
                {
                    throw new ArgumentNullException(nameof(dialogHost));
                }
            }
            else
            {
                // Handle failure to find active window gracefully? Or throw?
                // Original throws if not found
                throw new ArgumentNullException(nameof(dialogHost));
            }
        }

        SetValue(TemplateButtonCommandProperty, new RelayCommand<ContentDialogButton>(OnButtonClick));

        RegisterRuntimeEventHandlers();
    }

    public ContentDialog(ContentDialogHost? dialogHost)
    {
        DialogHostEx = dialogHost ?? throw new ArgumentNullException(nameof(dialogHost));

        SetValue(TemplateButtonCommandProperty, new RelayCommand<ContentDialogButton>(OnButtonClick));

        RegisterRuntimeEventHandlers();
    }

    private void RegisterRuntimeEventHandlers()
    {
        if (!System.ComponentModel.DesignerProperties.GetIsInDesignMode(this))
        {
            Loaded += static (sender, _) =>
            {
                var self = (ContentDialog) sender;
                self.OnLoadedInternal();
            };

            Unloaded += static (sender, _) =>
            {
                var self = (ContentDialog) sender;
                self.OnUnloadedInternal();
            };
        }
    }

    private ContentPresenter? _dialogHost;
    private ContentDialogHost? _dialogHostEx;

    private void SetLegacyDialogHost(ContentPresenter? value)
    {
        if (_dialogHostEx is not null)
        {
            throw new InvalidOperationException(
                "Cannot set DialogHost when DialogHostEx is already set."
            );
        }

        if (IsShowing)
        {
            throw new InvalidOperationException(
                "Cannot change DialogHost while the dialog is being shown."
            );
        }

        if (ReferenceEquals(_dialogHost, value))
        {
            return;
        }

        if (_dialogHost is not null)
        {
            ContentDialogHostBehavior.SetIsEnabled(_dialogHost, false);
        }

        _dialogHost = value;

        if (_dialogHost is not null)
        {
            ContentDialogHostBehavior.SetIsEnabled(_dialogHost, true);
        }

        UpdateIsLegacyHost();
    }

    [Obsolete("DialogHost is deprecated. Please use DialogHostEx instead.")]
    public ContentPresenter? DialogHost
    {
        get => _dialogHost;
        set
        {
            SetLegacyDialogHost(value);
        }
    }

    public ContentDialogHost? DialogHostEx
    {
        get => _dialogHostEx;
        set
        {
            if (_dialogHost is not null)
            {
                throw new InvalidOperationException(
                    "Cannot set DialogHostEx when DialogHost is already set."
                );
            }

            if (IsShowing)
            {
                throw new InvalidOperationException(
                    "Cannot change DialogHostEx while the dialog is being shown."
                );
            }

            if (!ReferenceEquals(_dialogHostEx, value))
            {
                _dialogHostEx = value;
            }

            UpdateIsLegacyHost();
        }
    }

    [Obsolete("ContentPresenter is deprecated. Please use DialogHost instead.")]
    public ContentPresenter? ContentPresenter { get; set; } = default;

    protected TaskCompletionSource<ContentDialogResult>? Tcs { get; set; }

    private bool IsShowing => Tcs is not null && !Tcs.Task.IsCompleted;

    private void UpdateIsLegacyHost()
    {
        SetValue(IsLegacyHostPropertyKey, _dialogHostEx is null);
    }

    public async Task<ContentDialogResult> ShowAsync(CancellationToken cancellationToken = default)
    {
        if (_dialogHost is null && _dialogHostEx is null)
        {
            throw new InvalidOperationException("DialogHost was not set");
        }

        Tcs = new TaskCompletionSource<ContentDialogResult>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        CancellationTokenRegistration tokenRegistration = cancellationToken.Register(
            o => Tcs.TrySetCanceled((CancellationToken) o!),
            cancellationToken
        );

        ContentDialogResult result = ContentDialogResult.None;

        try
        {
            if (_dialogHostEx is not null)
            {
                _dialogHostEx.Content = this;
            }
            else
            {
                _dialogHost!.Content = this;
            }

            result = await Tcs.Task;

            return result;
        }
        finally
        {
#if NET6_0_OR_GREATER
            await tokenRegistration.DisposeAsync();
#else
            tokenRegistration.Dispose();
#endif

            if (_dialogHostEx is not null && ReferenceEquals(_dialogHostEx.Content, this))
            {
                _dialogHostEx.Content = null;
            }
            else if (_dialogHost is not null && ReferenceEquals(_dialogHost.Content, this))
            {
                _dialogHost.Content = null;
            }

            OnClosed(result);
        }
    }

    public virtual void Hide(ContentDialogResult result = ContentDialogResult.None)
    {
        var closingEventArgs = new ContentDialogClosingEventArgs(ClosingEvent, this) { Result = result };

        RaiseEvent(closingEventArgs);

        if (!closingEventArgs.Cancel)
        {
            _ = Tcs?.TrySetResult(result);
        }
    }

    protected virtual void OnClosed(ContentDialogResult result)
    {
        var closedEventArgs = new ContentDialogClosedEventArgs(ClosedEvent, this) { Result = result };

        RaiseEvent(closedEventArgs);
    }

    private void OnButtonClick(ContentDialogButton button)
    {
        var buttonClickEventArgs = new ContentDialogButtonClickEventArgs(ButtonClickedEvent, this)
        {
            Button = button
        };

        RaiseEvent(buttonClickEventArgs);

        ContentDialogResult result = button switch
        {
            ContentDialogButton.Primary => ContentDialogResult.Primary,
            ContentDialogButton.Secondary => ContentDialogResult.Secondary,
            _ => ContentDialogResult.None
        };

        Hide(result);
    }

    private void OnLoadedInternal()
    {
        SetInitialFocus();
        RaiseEvent(new RoutedEventArgs(OpenedEvent));
    }

    private void OnUnloadedInternal()
    {
        // cleanup if needed
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new ContentDialogAutomationPeer(this);
    }
}


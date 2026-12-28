using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClashWorksModule.Ui;

/// <summary>
/// The clash review window's view: the layout, the grid's sorting and grouping, and the progress timer.
/// Its state and rules live in <see cref="ClashReviewViewModel"/>, its Revit calls in <see cref="ClashReviewHost"/>.
/// The command shows one window modelessly, so Revit keeps running its external events; a repeated command activates
/// the open window, and closing it disposes the host and the view model.
/// </summary>
public sealed partial class ClashReviewWindow : Window
{
    private const string ListLevelPath = $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.Level)}";
    private const string LevelIsUnassignedPath = $"{ListLevelPath}.{nameof(ClashListLevel.IsUnassigned)}";
    private const string LevelElevationPath = $"{ListLevelPath}.{nameof(ClashListLevel.Elevation)}";
    private const string LevelLabelPath = $"{ListLevelPath}.{nameof(ClashListLevel.Label)}";
    private const string ListGroupLevelPath = $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupLevel)}";
    private static readonly string[] _groupSortPaths =
    [
        $"{ListGroupLevelPath}.{nameof(ClashListLevel.Elevation)}",
        $"{ListGroupLevelPath}.{nameof(ClashListLevel.Label)}",
        $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupSortName)}",
    ];
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashReviewWindow>();

    // One review window: two would fight over the single review 3D view and its session, so the command activates the one already open.
    private static ClashReviewWindow? _open;

    private readonly ClashReviewHost _host;
    private readonly ClashReviewViewModel _viewModel;
    private readonly List<(string Property, ListSortDirection Direction)> _columnSorts = [];
    private ClashSettingsWindow? _settingsWindow;

    // Also retries selection checks that could not be queued while Revit was busy.
    private readonly DispatcherTimer _progressTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };

    public ClashReviewWindow(UIApplication application)
    {
        InitializeComponent();
        _host = new ClashReviewHost(application, _logger, this);
        _viewModel = new ClashReviewViewModel(_host, ClashOpeningSettings.Load(), _logger, ClashWallGroupSettings.Load());
        _viewModel.IssuesRefreshRequested += RefreshIssueView;
        _viewModel.ProjectIssuesChanged += ShowProjectIssues;
        _viewModel.PreviewChanged += ShowPreview;
        _viewModel.DeselectRequested += DeselectIssues;
        _viewModel.SelectIssueRequested += SelectIssue;
        _viewModel.WallScanUpdated += OnWallScanUpdated;
        _viewModel.VisibleIssueSource = () => Issues.Items.OfType<ClashIssue>();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _progressTimer.Tick += (_, _) => _viewModel.UpdateProgress();
        DataContext = _viewModel;
        _open = this;
    }

    /// <summary>Activates the window that is already open; false when there is none.</summary>
    public static bool ActivateExisting()
    {
        if (_open is not { } window)
        {
            return false;
        }

        BringToFront(window);
        return true;
    }

    /// <summary>Closes the open window while the application still runs, before Revit tears it down with its own windows.</summary>
    public static void CloseOpenWindow() => _open?.Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _open = null;
        _settingsWindow?.Close();
        _progressTimer.Stop();
        _viewModel.Close();
        _host.Dispose();
    }

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private void OpenSettingsWindow(object sender, RoutedEventArgs args)
    {
        if (_settingsWindow is { } existing)
        {
            BringToFront(existing);
            return;
        }

        var wallGroups = new ClashWallGroupsViewModel(
            _viewModel.WallGroupSettings,
            _viewModel.InitialWallScanForWindow,
            _viewModel.CountReportWallClashes(),
            onRefreshFromModel: () => _viewModel.RequestWallScan(),
            onSave: settings => _viewModel.ApplyWallGroupSettings(settings) ? null : _viewModel.StatusText);

        var window = new ClashSettingsWindow(_viewModel, wallGroups) { Owner = this };
        window.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow = window;
        window.Show();
    }

    private void OnWallScanUpdated(ClashWallScanSnapshot? snapshot, IReadOnlyDictionary<ClashGroupKey, int>? clashCounts, bool isScanning) =>
        _settingsWindow?.WallGroups.UpdateFromScan(snapshot, clashCounts, isScanning);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ClashReviewViewModel.ProgressActive) or nameof(ClashReviewViewModel.NeedsPreviewRetry))
        {
            _progressTimer.IsEnabled = _viewModel.ProgressActive || _viewModel.NeedsPreviewRetry;
        }
    }

    // A narrow window moves the side panel under the table: links and preview on the left, buttons and messages on the right.
    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs args)
    {
        // Below this width the 280 side column leaves the table less than about 380.
        bool stacked = args.NewSize.Width < 720;
        if (stacked)
        {
            SideColumn.Width = GridLength.Auto;
            SideSecondColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumnSpan(TableArea, 2);

            double preferredHeight = args.NewSize.Height * 0.3;
            double raisedHeight = Math.Max(130, preferredHeight);
            SidePanel.Height = Math.Min(200, raisedHeight);
            SidePanel.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(SidePanel, 3);
            Grid.SetColumn(SidePanel, 0);
            Grid.SetColumnSpan(SidePanel, 2);

            LinksScroll.MaxHeight = 60;
            // A short panel shrinks the preview instead of clipping it.
            PreviewRow.MinHeight = 0;
            ActionsRow.Height = new GridLength(0);
            Grid.SetRowSpan(SidePreview, 3);
            SideActions.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetRow(SideActions, 0);
            Grid.SetRowSpan(SideActions, 4);
            Grid.SetColumn(SideActions, 1);
        }
        else
        {
            SideColumn.Width = new GridLength(280);
            SideSecondColumn.Width = new GridLength(0);
            Grid.SetColumnSpan(TableArea, 1);

            SidePanel.Height = double.NaN;
            SidePanel.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetRow(SidePanel, 2);
            Grid.SetColumn(SidePanel, 1);
            Grid.SetColumnSpan(SidePanel, 1);

            LinksScroll.MaxHeight = 110;
            PreviewRow.MinHeight = 96;
            // The buttons' height and gap stay out of the two star rows, so preview and messages split the rest equally.
            ActionsRow.Height = new GridLength(46);
            Grid.SetRowSpan(SidePreview, 1);
            SideActions.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(SideActions, 2);
            Grid.SetRowSpan(SideActions, 2);
            Grid.SetColumn(SideActions, 0);
        }
    }

    // The handler alternates element/clash-zone zoom on repeated requests for the same clash.
    private void FocusIssue(object sender, RoutedEventArgs args) => _viewModel.FocusCommand.Execute(null);

    // The grid is the only way to open a clash, so Enter must work for keyboard and screen-reader users.
    private void FocusIssueOnEnter(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        _viewModel.FocusCommand.Execute(null);
    }

    private void OnIssueSelectionChanged(object sender, SelectionChangedEventArgs args) =>
        _viewModel.SetSelection(Issues.SelectedItems.OfType<ClashIssue>().ToArray(), Issues.SelectedItem as ClashIssue);

    private void OnAutoFixOpened(object sender, RoutedEventArgs args) => _viewModel.IsFixPanelOpen = false;

    private void OnFixPanelOpened(object sender, RoutedEventArgs args) => AutoFixPanelToggle.IsChecked = false;

    // The grid's source is the report's issues; the view model decides which rows pass the filters.
    private void ShowProjectIssues()
    {
        _columnSorts.Clear();
        foreach (DataGridColumn column in Issues.Columns)
        {
            column.SortDirection = null;
        }

        var view = new ListCollectionView(_viewModel.ProjectIssues);
        using (view.DeferRefresh())
        {
            view.Culture = CultureInfo.CurrentCulture;
            view.Filter = item => item is ClashIssue issue && _viewModel.IsListed(issue);
            if (_viewModel.HasListPlacement)
            {
                GroupIssues(view);
            }
        }
        Issues.ItemsSource = view;
    }

    private void RefreshIssueView()
    {
        if (Issues.ItemsSource is not ListCollectionView view)
        {
            return;
        }

        if (_viewModel.HasListPlacement && view.GroupDescriptions.Count == 0)
        {
            GroupIssues(view);
        }
        else
        {
            view.Refresh();
        }
    }

    private void DeselectIssues(ClashIssue[] blocked)
    {
        foreach (ClashIssue issue in blocked)
        {
            Issues.SelectedItems.Remove(issue);
        }
    }

    private void SelectIssue(ClashIssue issue)
    {
        Issues.SelectedItem = issue;
        Issues.ScrollIntoView(issue);
    }

    private void ShowPreview(string? path) => Preview.Source = path is null ? null : LoadPreview(path);

    // Decoding at thumbnail size (and closing the file) keeps selection changes cheap for large report images.
    private static BitmapImage? LoadPreview(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 220;
            image.CacheOption = BitmapCacheOption.OnLoad;
            // A Navisworks re-export may reuse the file name; WPF would show the old picture from its cache.
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not load clash preview {Path}", path);
            return null;
        }
    }

    private void GroupIssues(ListCollectionView view)
    {
        using (view.DeferRefresh())
        {
            // Preorder rows so WPF can append groups while refreshing the view.
            view.IsDataInGroupOrder = true;
            ApplySortDescriptions(view, grouped: true);
            view.GroupDescriptions.Add(new PropertyGroupDescription($"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupName)}")
            {
                StringComparison = StringComparison.OrdinalIgnoreCase,
            });
        }
    }

    private void ApplySortDescriptions(ListCollectionView view, bool grouped)
    {
        view.SortDescriptions.Clear();
        if (grouped)
        {
            foreach (string sortPath in _groupSortPaths)
            {
                view.SortDescriptions.Add(new SortDescription(sortPath, ListSortDirection.Ascending));
            }
        }

        bool hasLevelSort = false;
        foreach ((string property, ListSortDirection direction) in _columnSorts)
        {
            if (property == LevelElevationPath)
            {
                hasLevelSort = true;
                view.SortDescriptions.Add(new SortDescription(LevelIsUnassignedPath, ListSortDirection.Ascending));
                view.SortDescriptions.Add(new SortDescription(LevelElevationPath, direction));
                view.SortDescriptions.Add(new SortDescription(LevelLabelPath, direction));
            }
            else
            {
                view.SortDescriptions.Add(new SortDescription(property, direction));
            }
        }

        if (grouped)
        {
            if (!hasLevelSort)
            {
                view.SortDescriptions.Add(new SortDescription(LevelElevationPath, ListSortDirection.Ascending));
                view.SortDescriptions.Add(new SortDescription(LevelLabelPath, ListSortDirection.Ascending));
            }
            view.SortDescriptions.Add(new SortDescription(nameof(ClashIssue.ListOrder), ListSortDirection.Ascending));
        }
    }

    private void SortIssues(object sender, DataGridSortingEventArgs args)
    {
        if (Issues.ItemsSource is not ListCollectionView view || string.IsNullOrEmpty(args.Column.SortMemberPath))
        {
            return;
        }

        args.Handled = true;
        string property = args.Column.SortMemberPath;
        bool grouped = view.GroupDescriptions.Count > 0;
        ListSortDirection direction;
        if (args.Column.SortDirection is { } current)
        {
            direction = current == ListSortDirection.Ascending
                ? ListSortDirection.Descending : ListSortDirection.Ascending;
        }
        else if (grouped && property == LevelElevationPath && _columnSorts.Count == 0)
        {
            direction = ListSortDirection.Descending;
        }
        else
        {
            direction = ListSortDirection.Ascending;
        }

        bool addToSort = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (!addToSort)
        {
            _columnSorts.Clear();
            foreach (DataGridColumn column in Issues.Columns)
            {
                if (!ReferenceEquals(column, args.Column))
                {
                    column.SortDirection = null;
                }
            }
        }

        int existingIndex = _columnSorts.FindIndex(item => item.Property == property);
        if (existingIndex >= 0)
        {
            _columnSorts[existingIndex] = (property, direction);
        }
        else
        {
            _columnSorts.Add((property, direction));
        }

        using (view.DeferRefresh())
        {
            ApplySortDescriptions(view, grouped);
        }
        args.Column.SortDirection = direction;
    }
}

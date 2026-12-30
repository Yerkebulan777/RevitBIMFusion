using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Revit.DB;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Settings;

namespace AutoDimensionModule.Ui;

public partial class DimensionSettingsWindow : Window
{
    private const string PerimeterSection = "ПЕРИМЕТР";
    private const string RoomSection = "ПОМЕЩЕНИЯ";
    private const string PlanSection = "ОБРАБОТКА";
    private const string DimensionsSection = "РАЗМЕРЫ";

    private readonly ObservableCollection<StageRow> _steps = [];
    private readonly List<ThresholdRow> _rows = [];
    private readonly DimensionCategoryRow _dimensionsCategory;
    private DimensionAlgorithmSettings _settings;

    // Category checkbox state for the command; null without an active view or with debug off (category untouched).
    public bool? DimensionsVisible => _dimensionsCategory.CanShow ? _dimensionsCategory.Shown : null;

    public DimensionSettingsWindow(Document? document, View? view)
    {
        InitializeComponent();
        Loaded += (_, _) => WindowWorkArea.Fit(this);
        _settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        DimensionAlgorithmSettings settings = _settings;
        BindDimensionTypes(document, settings);
        _dimensionsCategory = new DimensionCategoryRow(DimensionsSection, DimStyleToggle.IsDimensionsCategoryShown(document, view));

        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            var row = new ThresholdRow(info, settings.Values[info.Name]);
            row.PropertyChanged += Row_PropertyChanged;
            _rows.Add(row);
        }

        BindSteps(settings);
        ((CollectionViewSource)Resources["StepsView"]).Source = _steps;
        StatusText.ToolTip = DimensionAlgorithmSettings.FilePath;
        StepList.SelectedIndex = 0;
        RefreshValidationStatus();
    }

    private void BindDimensionTypes(Document? document, DimensionAlgorithmSettings settings)
    {
        List<DimensionType> types = document is null ? [] : PlanDimensionCoordinator.CollectLinearDimensionTypes(document);
        if (types.Count == 0)
        {
            return;
        }

        string[] names = [.. types.Select(static type => type.Name)];
        BindTypeCombo(ComboHorizontal, types, names, settings.HorizontalTypeName);
        BindTypeCombo(ComboVertical, types, names, settings.VerticalTypeName);
        Closed += (_, _) =>
        {
            ComboHorizontal.ItemsSource = null;
            ComboVertical.ItemsSource = null;
        };
    }

    private static void BindTypeCombo(ComboBox combo, IReadOnlyList<DimensionType> types, string[] names, string? savedName)
    {
        combo.IsEnabled = true;
        combo.ItemsSource = types;
        combo.DisplayMemberPath = nameof(Element.Name);
        combo.SelectedIndex = DimensionAlgorithmSettings.FindSavedTypeIndex(names, savedName);
    }

    private void BindSteps(DimensionAlgorithmSettings settings)
    {
        _steps.Clear();
        foreach (StageInfo stage in DimensionSettingsCatalog.OrderedStages)
        {
            string section = stage.Section switch
            {
                StageSection.Perimeter => PerimeterSection,
                StageSection.Rooms => RoomSection,
                StageSection.Processing => PlanSection,
                _ => DimensionsSection,
            };
            _steps.Add(new StepRow(stage.Step, section) { DebugEnabled = settings.DebugEnabled[stage.Step], Shown = settings.Shown[stage.Step] });
        }

        _steps.Add(_dimensionsCategory);
        _dimensionsCategory.Reset();

        PerimeterVisibilityBox.IsChecked = settings.PerimeterEnabled;
        RoomVisibilityBox.IsChecked = settings.RoomsEnabled;
        DimensionsVisibilityBox.IsChecked = settings.DimensionsEnabled;
        foreach (StepRow step in StepRows)
        {
            step.ExecutionEnabled = settings.IsGroupEnabled(step.Step) && settings.IsExecutionOptionEnabled(step.Step);
        }

        _dimensionsCategory.ExecutionEnabled = settings.DimensionsEnabled;
    }

    private void GroupVisibility_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        string section = box == PerimeterVisibilityBox ? PerimeterSection
            : box == RoomVisibilityBox ? RoomSection : DimensionsSection;
        foreach (StepRow step in StepRows.Where(step => step.Section == section))
        {
            step.ExecutionEnabled = box.IsChecked == true && _settings.IsExecutionOptionEnabled(step.Step);
        }

        if (section == DimensionsSection)
        {
            _dimensionsCategory.ExecutionEnabled = box.IsChecked == true;
        }
    }

    // The list also holds the Dimensions category row, which has no step.
    private IEnumerable<StepRow> StepRows => _steps.OfType<StepRow>();

    private StageRow? SelectedStep => StepList.SelectedItem as StageRow;

    private void StepList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedStep();

    private void ShowSelectedStep()
    {
        if (SelectedStep is not StageRow step)
        {
            return;
        }

        ParamTitle.Text = step.Order + "  " + step.Name;
        HintTitle.Text = ParamTitle.Text;
        HintText.Text = step.Description;
        HintText.ToolTip = null;
        HintRange.Text = string.Empty;
        List<ThresholdRow> shown = step is StepRow stage ? [.. _rows.Where(row => Array.IndexOf(row.Info.Steps, stage.Step) >= 0)] : [];
        ParamList.ItemsSource = shown;
        EmptyText.Visibility = shown.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private void Value_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ThresholdRow row })
        {
            return;
        }

        if (sender is TextBox box)
        {
            box.SelectAll();
        }
        HintTitle.Text = row.Label;
        HintText.Text = row.Hint;
        HintText.ToolTip = row.DetailedHint + "\n" + row.StepsText;
        HintRange.Text = row.RangeText + "   ·   по умолчанию " + row.DefaultText;
    }

    private void ResetRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ThresholdRow row })
        {
            row.RestoreDefaultValue();
        }
    }

    private void ResetStep_Click(object sender, RoutedEventArgs e)
    {
        if (ParamList.ItemsSource is not IEnumerable<ThresholdRow> shown)
        {
            return;
        }

        foreach (ThresholdRow row in shown)
        {
            row.RestoreDefaultValue();
        }
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (ThresholdRow row in _rows)
        {
            row.RestoreDefaultValue();
        }

        string? selected = SelectedStep?.Order;
        DimensionAlgorithmSettings defaults = DimensionAlgorithmSettings.CreateDefault();
        _settings = defaults;
        BindSteps(defaults);
        ReselectStage(selected);
    }

    // Stage rows are re-created by the reset, so the row is found again by its unique number.
    private void ReselectStage(string? order)
    {
        StepList.SelectedItem = _steps.FirstOrDefault(step => step.Order == order) ?? _steps[0];
        RefreshValidationStatus();
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThresholdRow.IsModified))
        {
            RefreshValidationStatus();
        }
    }

    private void RefreshValidationStatus()
    {
        int modified = _rows.Count(static row => row.IsModified);
        int invalid = _rows.Count(static row => !row.IsValid);

        foreach (StepRow step in StepRows)
        {
            step.HasModified = _rows.Any(row => row.IsModified && Array.IndexOf(row.Info.Steps, step.Step) >= 0);
        }

        StatusText.Text = !ComboHorizontal.IsEnabled && invalid == 0 && modified == 0
            ? "В документе нет линейных типов размеров."
            : invalid > 0 ? "Неверных значений: " + invalid + " — исправьте, чтобы применить."
            : modified > 0 ? "Изменено параметров: " + modified + "."
            : "Все параметры по умолчанию.";
        StatusText.Foreground = (Brush)Resources[invalid > 0 ? "ErrorBrush" : "MutedBrush"];
        ButtonApply.IsEnabled = invalid == 0;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!ButtonApply.IsEnabled)
        {
            return;
        }

        var horizontal = ComboHorizontal.SelectedItem as DimensionType;
        var vertical = ComboVertical.SelectedItem as DimensionType;
        if (ComboHorizontal.IsEnabled && (horizontal is null || vertical is null))
        {
            _ = MessageBox.Show(this, "Выберите типы горизонтальных и вертикальных размеров.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DimensionAlgorithmSettings settings = _settings;
        settings.PerimeterEnabled = PerimeterVisibilityBox.IsChecked == true;
        settings.RoomsEnabled = RoomVisibilityBox.IsChecked == true;
        settings.DimensionsEnabled = DimensionsVisibilityBox.IsChecked == true;
        foreach (StepRow step in StepRows)
        {
            if (step.CanToggleExecution)
            {
                settings.SetOptionalStageEnabled(step.Step, step.ExecutionEnabled);
            }
            settings.Shown[step.Step] = step.Shown;
            settings.DebugEnabled[step.Step] = step.DebugEnabled;
        }

        foreach (ThresholdRow row in _rows)
        {
            settings.Values[row.Info.Name] = row.Value;
        }

        if (horizontal is not null && vertical is not null)
        {
            settings.HorizontalTypeName = horizontal.Name;
            settings.VerticalTypeName = vertical.Name;
        }

        if (!settings.TrySave(DimensionAlgorithmSettings.FilePath))
        {
            _ = MessageBox.Show(this, "Не удалось записать файл настроек:\n" + DimensionAlgorithmSettings.FilePath, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && e.Key == Key.S)
        {
            Apply_Click(sender, e);
            e.Handled = true;
        }
    }
}

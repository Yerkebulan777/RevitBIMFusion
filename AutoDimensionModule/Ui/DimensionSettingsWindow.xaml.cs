using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace AutoDimensionModule.Ui;

/// <summary>
/// Окно AUTODIM → Settings: типы H/V, порядок шагов, выполнение 03, 11–13 и 16, видимость слоёв и категорий «Помещения» и «Размеры», пороги <see cref="DimensionThresholds"/>.
/// «Применить» пишет алгоритм и типы H/V в <see cref="DimensionAlgorithmSettings.FilePath"/>.
/// </summary>
public partial class DimensionSettingsWindow : Window
{
    private const string PerimeterSection = "ПЕРИМЕТР И ГРАНИ";
    private const string RoomSection = "ПОМЕЩЕНИЕ · каждая комната";
    private const string PlanSection = "ПЛАН · все помещения";
    private const string DimensionsSection = "РАЗМЕРЫ";

    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly List<ThresholdRow> _rows = [];

    public DimensionSettingsWindow(Document? document)
    {
        InitializeComponent();
        if (!DimensionAlgorithmSettings.CanReorderSteps)
        {
            OrderControls.Visibility = System.Windows.Visibility.Collapsed;
            OrderHint.Visibility = System.Windows.Visibility.Collapsed;
        }

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        BindDimensionTypes(document, settings);

        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            var row = new ThresholdRow(info, settings.Values[info.Name]);
            row.PropertyChanged += Row_PropertyChanged;
            _rows.Add(row);
        }

        BindSteps(settings);
        BindFlags(settings);
        ((CollectionViewSource)Resources["StepsView"]).Source = _steps;
        StatusText.ToolTip = DimensionAlgorithmSettings.FilePath;
        StepList.SelectedIndex = 0;
        RefreshStatus();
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
        combo.SelectedIndex = DimensionAlgorithmSettings.IndexOfName(names, savedName);
    }

    private void BindSteps(DimensionAlgorithmSettings settings)
    {
        _steps.Clear();
        AddFixed(DimStep.Contour, PerimeterSection, settings);
        AddFixed(DimStep.Perim, PerimeterSection, settings);
        AddSteps(StageGroup.Preparation, PerimeterSection, settings);
        AddFixed(DimStep.Finish, RoomSection, settings);
        AddSteps(StageGroup.Room, RoomSection, settings);
        AddSteps(StageGroup.Plan, PlanSection, settings);
        AddFixed(DimStep.DupRef, PlanSection, settings);
        AddFixed(DimStep.Lines, PlanSection, settings);
        AddFixed(DimStep.Dimensions, DimensionsSection, settings);
        AddFixed(DimStep.Text, DimensionsSection, settings);
        _steps.Add(new StepRow(DimStep.Analysis, DimensionsSection)
        {
            Enabled = settings.AnalysisEnabled,
            DebugEnabled = settings.DebugEnabled[DimStep.Analysis],
            Shown = settings.Shown[DimStep.Analysis],
        });
        foreach (StepRow row in _steps)
        {
            row.PropertyChanged += Step_PropertyChanged;
        }
    }

    private void AddSteps(StageGroup group, string section, DimensionAlgorithmSettings settings)
    {
        foreach (DimStepState state in settings.StepsOf(group))
        {
            _steps.Add(new StepRow(state.Step, section)
            {
                Enabled = state.Enabled,
                DebugEnabled = settings.DebugEnabled[state.Step],
                Shown = settings.Shown[state.Step],
            });
        }
    }

    private void Step_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StepRow.DebugEnabled))
        {
            UpdateCategoryLocks();
        }
    }

    // Как у слоёв этапов: без отладки хотя бы одного этапа галочки категорий выключены и заблокированы.
    private void UpdateCategoryLocks()
    {
        var categories = DimensionVisibility.Categories(_steps.Select(static step => step.DebugEnabled),
            RoomCategoryBox.IsChecked == true, DimensionsCategoryBox.IsChecked == true);
        RoomCategoryBox.IsEnabled = categories.CanShow;
        DimensionsCategoryBox.IsEnabled = categories.CanShow;
        RoomCategoryBox.IsChecked = categories.Rooms;
        DimensionsCategoryBox.IsChecked = categories.Dimensions;
    }

    // Общие флажки окна — не шаги: порядок шагов их не трогает.
    private void BindFlags(DimensionAlgorithmSettings settings)
    {
        RoomCategoryBox.IsChecked = settings.RoomCategoryShown;
        DimensionsCategoryBox.IsChecked = settings.DimensionsCategoryShown;
        UpdateCategoryLocks();
    }

    private void AddFixed(DimStep step, string section, DimensionAlgorithmSettings settings)
        => _steps.Add(new StepRow(step, section) { Enabled = settings.IsEnabled(step), DebugEnabled = settings.DebugEnabled[step], Shown = settings.Shown[step] });

    private StepRow? SelectedStep => StepList.SelectedItem as StepRow;

    private void StepList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedStep();

    private void ShowSelectedStep()
    {
        UpdateMoveButtons();
        if (SelectedStep is not StepRow step)
        {
            return;
        }

        ParamTitle.Text = step.Order + "  " + step.Name;
        HintTitle.Text = ParamTitle.Text;
        HintText.Text = step.Description;
        HintText.ToolTip = null;
        HintRange.Text = string.Empty;
        List<ThresholdRow> shown = [.. _rows.Where(row => Array.IndexOf(row.Info.Steps, step.Step) >= 0)];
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
            row.Reset();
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
            row.Reset();
        }
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (ThresholdRow row in _rows)
        {
            row.Reset();
        }

        DimStep? selected = SelectedStep?.Step;
        DimensionAlgorithmSettings defaults = DimensionAlgorithmSettings.CreateDefault();
        BindSteps(defaults);
        BindFlags(defaults);
        Reselect(selected);
    }

    private void DefaultOrder_Click(object sender, RoutedEventArgs e)
    {
        DimStep? selected = SelectedStep?.Step;
        StepRow.RestoreDefaultOrder(_steps);
        Reselect(selected);
    }

    private void Reselect(DimStep? selected)
    {
        StepList.SelectedItem = _steps.FirstOrDefault(step => step.Step == selected) ?? _steps[0];
        RefreshStatus();
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int delta)
    {
        if (SelectedStep is not StepRow step || !CanMove(step, delta))
        {
            return;
        }

        int index = _steps.IndexOf(step);
        _steps.Move(index, index + delta);
        StepList.SelectedItem = step;
        StepList.ScrollIntoView(step);
        UpdateMoveButtons();
        RefreshStatus();
    }

    // Соседний шаг той же группы и тоже подвижный: отделка и размеры остаются на месте.
    private bool CanMove(StepRow step, int delta)
    {
        int target = _steps.IndexOf(step) + delta;
        return DimensionAlgorithmSettings.CanReorderSteps
            && step.IsMovable
            && target >= 0
            && target < _steps.Count
            && _steps[target].IsMovable
            && _steps[target].Section == step.Section;
    }

    private void UpdateMoveButtons()
    {
        StepRow? step = SelectedStep;
        ButtonUp.IsEnabled = step is not null && CanMove(step, -1);
        ButtonDown.IsEnabled = step is not null && CanMove(step, +1);
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThresholdRow.IsModified))
        {
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        int modified = _rows.Count(static row => row.IsModified);
        int invalid = _rows.Count(static row => !row.IsValid);

        foreach (StepRow step in _steps)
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

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Steps.Clear();
        foreach (StepRow step in _steps)
        {
            settings.Shown[step.Step] = step.Shown;
            settings.DebugEnabled[step.Step] = step.DebugEnabled;

            if (step.IsMovable)
            {
                settings.Steps.Add(new DimStepState(step.Step, step.Enabled));
            }
            else if (step.Step == DimStep.Analysis)
            {
                settings.AnalysisEnabled = step.Enabled;
            }
            else if (step.Step == DimStep.DupRef)
            {
                settings.LineSelectionEnabled = step.Enabled;
            }
            else if (step.Step == DimStep.Lines)
            {
                settings.LinesEnabled = step.Enabled;
            }
        }

        settings.RoomCategoryShown = RoomCategoryBox.IsChecked == true;
        settings.DimensionsCategoryShown = DimensionsCategoryBox.IsChecked == true;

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

        DimensionAlgorithmSettings.AnalysisThisSession = settings.AnalysisEnabled;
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

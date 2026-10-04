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
/// Окно AUTODIM → Settings: типы H/V, порядок и включение шагов 04–12, пороги <see cref="DimensionThresholds"/>.
/// «Применить» пишет алгоритм в <see cref="DimensionAlgorithmSettings.FilePath"/> и имена типов в
/// <see cref="PlanDimensionTypePreferences.FilePath"/>. Хост повторяет Run, если изменены порядок, шаги или пороги.
/// </summary>
public partial class DimensionSettingsWindow : Window
{
    private const string PerimeterSection = "ПЕРИМЕТР";
    private const string RoomSection = "ПОМЕЩЕНИЕ · каждая комната";
    private const string PlanSection = "ПЛАН · все помещения";
    private const string DimensionsSection = "РАЗМЕРЫ";

    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly List<ThresholdRow> _rows = [];
    private readonly DimensionAlgorithmSettings _loaded;

    public DimensionSettingsWindow(Document? document)
    {
        InitializeComponent();
        BindDimensionTypes(document);

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        _loaded = settings;
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            var row = new ThresholdRow(info, settings.Values[info.Name]);
            row.PropertyChanged += Row_PropertyChanged;
            _rows.Add(row);
        }

        BindSteps(settings);
        ((CollectionViewSource)Resources["StepsView"]).Source = _steps;
        FileText.Text = DimensionAlgorithmSettings.FilePath;
        StepList.SelectedIndex = 0;
        RefreshStatus();
    }

    private void BindDimensionTypes(Document? document)
    {
        List<DimensionType> types = document is null ? [] : PlanDimensionCoordinator.CollectLinearDimensionTypes(document);
        if (types.Count == 0)
        {
            return;
        }

        string[] names = [.. types.Select(static type => type.Name)];
        PlanDimensionTypeNames? saved = PlanDimensionTypePreferences.TryLoad(PlanDimensionTypePreferences.FilePath);
        BindTypeCombo(ComboHorizontal, types, names, saved?.Horizontal);
        BindTypeCombo(ComboVertical, types, names, saved?.Vertical);
        Closed += (_, _) =>
        {
            ComboHorizontal.ItemsSource = null;
            ComboVertical.ItemsSource = null;
        };
    }

    private static void BindTypeCombo(ComboBox combo, IReadOnlyList<DimensionType> types, IReadOnlyList<string> names, string? savedName)
    {
        combo.IsEnabled = true;
        combo.ItemsSource = types;
        combo.DisplayMemberPath = nameof(Element.Name);
        combo.SelectedIndex = PlanDimensionTypePreferences.IndexOfName(names, savedName);
    }

    private void BindSteps(DimensionAlgorithmSettings settings)
    {
        _steps.Clear();
        AddFixed(DimStep.Contour, PerimeterSection, settings);
        AddFixed(DimStep.Perim, PerimeterSection, settings);
        AddFixed(DimStep.Finish, RoomSection, settings);
        foreach (DimStepState state in settings.Steps)
        {
            string section = DimensionSettingsCatalog.IsRoomStep(state.Step) ? RoomSection : PlanSection;
            _steps.Add(new StepRow(state.Step, section) { Enabled = state.Enabled, Shown = settings.Shown[state.Step] });
        }
        AddFixed(DimStep.DupRef, DimensionsSection, settings);
        AddFixed(DimStep.Dimensions, DimensionsSection, settings);
        AddFixed(DimStep.Text, DimensionsSection, settings);
        _steps.Add(new StepRow(DimStep.Analysis, DimensionsSection) { Enabled = settings.AnalysisEnabled });
        RoomsShownBox.IsChecked = settings.RoomsShown;
    }

    private void AddFixed(DimStep step, string section, DimensionAlgorithmSettings settings)
        => _steps.Add(new StepRow(step, section) { Shown = settings.Shown[step] });

    // Порядок, включение шагов или пороги отличаются от файла на момент открытия окна.
    public bool AlgorithmChanged { get; private set; }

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
        ParamDescription.Text = step.Description;
        List<ThresholdRow> shown = [.. _rows.Where(row => Array.IndexOf(row.Info.Steps, step.Step) >= 0)];
        ParamList.ItemsSource = shown;
        EmptyText.Visibility = shown.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private void Value_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: ThresholdRow row } box)
        {
            return;
        }

        box.SelectAll();
        HintTitle.Text = row.Label;
        HintText.Text = row.Hint;
        HintRange.Text = row.RangeText + "   ·   по умолчанию " + row.DefaultText + "   ·   " + row.StepsText;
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
        BindSteps(DimensionAlgorithmSettings.CreateDefault());
        Reselect(selected);
    }

    private void DefaultOrder_Click(object sender, RoutedEventArgs e)
    {
        DimStep? selected = SelectedStep?.Step;
        var shown = _steps.ToDictionary(static step => step.Step, static step => step.Shown);
        bool rooms = RoomsShownBox.IsChecked == true;
        BindSteps(DimensionAlgorithmSettings.CreateDefault());
        foreach (StepRow step in _steps)
        {
            step.Shown = shown[step.Step];
        }

        RoomsShownBox.IsChecked = rooms;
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
        return step.IsMovable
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
            if (step.IsMovable)
            {
                settings.Steps.Add(new DimStepState(step.Step, step.Enabled));
            }
            else if (step.Step == DimStep.Analysis)
            {
                settings.AnalysisEnabled = step.Enabled;
            }
        }

        settings.RoomsShown = RoomsShownBox.IsChecked == true;

        foreach (ThresholdRow row in _rows)
        {
            settings.Values[row.Info.Name] = row.Value;
        }

        if (!settings.TrySave(DimensionAlgorithmSettings.FilePath))
        {
            _ = MessageBox.Show(this, "Не удалось записать файл настроек:\n" + DimensionAlgorithmSettings.FilePath, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (horizontal is not null
            && vertical is not null
            && !PlanDimensionTypePreferences.TrySave(PlanDimensionTypePreferences.FilePath, new PlanDimensionTypeNames(horizontal.Name, vertical.Name)))
        {
            _ = MessageBox.Show(this, "Не удалось записать типы размеров:\n" + PlanDimensionTypePreferences.FilePath, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AlgorithmChanged = !settings.SameAlgorithm(_loaded);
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

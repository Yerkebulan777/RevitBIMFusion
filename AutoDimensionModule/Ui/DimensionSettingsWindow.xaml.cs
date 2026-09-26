using AutoDimensionModule.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace AutoDimensionModule.Ui;

/// <summary>
/// Окно AUTODIM → Settings: порядок и включение шагов 04–08, 10–11 и пороги <see cref="DimensionThresholds"/>.
/// «Применить» сохраняет <see cref="DimensionAlgorithmSettings.FilePath"/>; хост затем либо повторяет Run
/// (изменён порядок, включение шагов или пороги), либо только выставляет видимость на виде.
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

    public DimensionSettingsWindow()
    {
        InitializeComponent();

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

    private void FillSteps(DimensionAlgorithmSettings settings)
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

        AddFixed(DimStep.Dimensions, DimensionsSection, settings);
        AddFixed(DimStep.Text, DimensionsSection, settings);
        Renumber();
    }

    private void AddFixed(DimStep step, string section, DimensionAlgorithmSettings settings)
        => _steps.Add(new StepRow(step, section) { Shown = settings.Shown[step] });

    private void BindSteps(DimensionAlgorithmSettings settings)
    {
        FillSteps(settings);
        RoomsShownBox.IsChecked = settings.RoomsShown;
    }

    private void Renumber()
    {
        for (int i = 0; i < _steps.Count; i++)
        {
            _steps[i].Order = (i + 1).ToString("00");
        }
    }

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
        EmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        Renumber();
        UpdateMoveButtons();
        RefreshStatus();
    }

    // Соседний шаг той же группы и тоже подвижный: Finish и 14 Dimensions остаются на месте.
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
        int modified = 0;
        int invalid = 0;
        foreach (ThresholdRow row in _rows)
        {
            modified += row.IsModified ? 1 : 0;
            invalid += row.IsValid ? 0 : 1;
        }

        foreach (StepRow step in _steps)
        {
            step.HasModified = _rows.Any(row => row.IsModified && Array.IndexOf(row.Info.Steps, step.Step) >= 0);
        }

        if (invalid > 0)
        {
            StatusText.Text = "Неверных значений: " + invalid + " — исправьте, чтобы применить.";
        }
        else if (modified > 0)
        {
            StatusText.Text = "Изменено параметров: " + modified + ".";
        }
        else
        {
            StatusText.Text = "Все параметры по умолчанию.";
        }

        string brushKey = invalid > 0 ? "ErrorBrush" : "MutedBrush";
        StatusText.Foreground = (Brush)Resources[brushKey];
        ButtonApply.IsEnabled = invalid == 0;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!ButtonApply.IsEnabled)
        {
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

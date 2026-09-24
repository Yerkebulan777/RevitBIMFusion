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
/// Окно AUTODIM → Settings: порядок и включение шагов 04–13 и пороги <see cref="DimensionThresholds"/>.
/// Сохраняет <see cref="DimensionAlgorithmSettings.FilePath"/>; прогон читает файл при каждом запуске.
/// </summary>
public partial class DimensionSettingsWindow : Window
{
    private const string PerimeterSection = "ПЕРИМЕТР";
    private const string RoomSection = "ПОМЕЩЕНИЕ · каждая комната";
    private const string PlanSection = "ПЛАН · все помещения";
    private const string DimensionsSection = "РАЗМЕРЫ";

    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly List<ThresholdRow> _rows = [];

    public DimensionSettingsWindow()
    {
        InitializeComponent();

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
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

    private StepRow? SelectedStep => StepList.SelectedItem as StepRow;

    // Выбор шага закрывает поиск: очистка поля сама покажет параметры шага.
    private void StepList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = string.Empty;
            return;
        }

        ShowSelectedStep();
    }

    private void ShowSelectedStep()
    {
        UpdateMoveButtons();
        if (SelectedStep is not StepRow step)
        {
            return;
        }

        ParamTitle.Text = step.Order + "  " + step.Name;
        ParamDescription.Text = step.Description;
        ShowRows(_rows.Where(row => Array.IndexOf(row.Info.Steps, step.Step) >= 0));
        ButtonResetStep.Content = "Сбросить параметры шага";
        ButtonResetStep.IsEnabled = true;
    }

    private void ShowRows(IEnumerable<ThresholdRow> rows)
    {
        List<ThresholdRow> shown = [.. rows];
        ParamList.ItemsSource = shown;
        EmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim();
        bool searching = query.Length > 0;
        SearchPlaceholder.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        SearchClear.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        if (!searching)
        {
            ShowSelectedStep();
            return;
        }

        List<ThresholdRow> found = [.. _rows.Where(row => Matches(row, query))];
        ParamTitle.Text = "Поиск: «" + query + "»";
        ParamDescription.Text = "Найдено параметров: " + found.Count + ". Шаги, на которые влияет значение, — под названием.";
        ShowRows(found);
        ButtonResetStep.Content = "Сбросить найденные";
        ButtonResetStep.IsEnabled = found.Count > 0;
    }

    private static bool Matches(ThresholdRow row, string query)
        => row.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.Hint.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.StepsText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.Info.Name.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        _ = SearchBox.Focus();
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
            StatusText.Text = "Неверных значений: " + invalid + " — исправьте, чтобы сохранить.";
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
        ButtonOk.IsEnabled = invalid == 0;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!ButtonOk.IsEnabled)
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

        DialogResult = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && e.Key == Key.S)
        {
            Ok_Click(sender, e);
            e.Handled = true;
        }
        else if (control && e.Key == Key.F)
        {
            _ = SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }
}

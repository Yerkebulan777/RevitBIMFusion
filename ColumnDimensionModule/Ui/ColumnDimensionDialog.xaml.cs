using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Autodesk.Revit.DB;
using ColumnDimensionModule.Core;
using ColumnDimensionModule.Models;
using Microsoft.Extensions.Logging;

namespace ColumnDimensionModule.Ui;

/// <summary>Диалог выбора режима образмеривания колонн и настроек рядов размеров.</summary>
public partial class ColumnDimensionDialog : Window
{
    private readonly IReadOnlyList<DimensionType> _dimensionTypes;
    private readonly ILogger _logger;

    /// <summary>Выбранные пользователем параметры; null, пока диалог не подтверждён.</summary>
    public ColumnDimensionOptions? Options { get; private set; }

    public ColumnDimensionDialog(IReadOnlyList<DimensionType> dimensionTypes, ColumnDimensionSettings settings, ILogger logger)
    {
        _dimensionTypes = dimensionTypes;
        _logger = logger;

        InitializeComponent();

        ComboBoxDimensionType.ItemsSource = dimensionTypes;
        ComboBoxDimensionType.DisplayMemberPath = nameof(Element.Name);

        ApplySettings(settings);
    }

    private void ApplySettings(ColumnDimensionSettings settings)
    {
        RadioButtonVisibleInView.IsChecked = settings.DimensionVisibleInView;
        RadioButtonSelected.IsChecked = !settings.DimensionVisibleInView;

        DimensionType? savedType = _dimensionTypes.FirstOrDefault(type => type.Name == settings.SelectedDimensionTypeName);
        ComboBoxDimensionType.SelectedItem = savedType ?? _dimensionTypes[0];

        CheckBoxFirstRow.IsChecked = settings.FirstRowEnabled;
        TextBoxFirstRow.Text = settings.FirstRowIndentMm;
        CheckBoxSecondRow.IsChecked = settings.SecondRowEnabled;
        TextBoxSecondRow.Text = settings.SecondRowIndentMm;

        FirstRow_Checked(CheckBoxFirstRow, new RoutedEventArgs());
        SecondRow_Checked(CheckBoxSecondRow, new RoutedEventArgs());
    }

    private void FirstRow_Checked(object sender, RoutedEventArgs e)
        => UpdateRowEnabled(CheckBoxFirstRow, LabelFirstRow, TextBoxFirstRow, LabelFirstRowMm);

    private void SecondRow_Checked(object sender, RoutedEventArgs e)
        => UpdateRowEnabled(CheckBoxSecondRow, LabelSecondRow, TextBoxSecondRow, LabelSecondRowMm);

    private static void UpdateRowEnabled(CheckBox checkBox, Label label, TextBox textBox, Label unitLabel)
    {
        bool enabled = checkBox.IsChecked == true;
        label.IsEnabled = enabled;
        textBox.IsEnabled = enabled;
        unitLabel.IsEnabled = enabled;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (ComboBoxDimensionType.SelectedItem is not DimensionType selectedType)
        {
            _logger.LogWarning("Не выбран тип размера — диалог закрыт без выполнения.");
            DialogResult = false;
            return;
        }

        _ = double.TryParse(TextBoxFirstRow.Text, out double firstRowIndentMm);
        _ = double.TryParse(TextBoxSecondRow.Text, out double secondRowIndentMm);

        Options = new ColumnDimensionOptions(
            selectedType,
            RadioButtonVisibleInView.IsChecked == true,
            CheckBoxFirstRow.IsChecked == true,
            firstRowIndentMm,
            CheckBoxSecondRow.IsChecked == true,
            secondRowIndentMm);

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Return or Key.Space)
        {
            Ok_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using System.Windows;
using System.Windows.Input;

namespace AutoDimensionModule.Ui;

/// <summary>Диалог выбора типов линейных размеров для горизонтальных и вертикальных цепочек.</summary>
public partial class PlanDimensionDialog : Window
{
    private readonly IReadOnlyList<DimensionType> _dimensionTypes;
    private readonly ILogger _logger;

    /// <summary>Выбранные пользователем типы; null, пока диалог не подтверждён.</summary>
    public DimensionType? HorizontalDimensionType { get; private set; }

    public DimensionType? VerticalDimensionType { get; private set; }

    public PlanDimensionDialog(IReadOnlyList<DimensionType> dimensionTypes, PlanDimensionSettings settings, ILogger logger)
    {
        _dimensionTypes = dimensionTypes;
        _logger = logger;

        InitializeComponent();

        ComboBoxHorizontalDimensionType.ItemsSource = dimensionTypes;
        ComboBoxHorizontalDimensionType.DisplayMemberPath = nameof(Element.Name);
        ComboBoxVerticalDimensionType.ItemsSource = dimensionTypes;
        ComboBoxVerticalDimensionType.DisplayMemberPath = nameof(Element.Name);

        ApplySettings(settings);
    }

    private void ApplySettings(PlanDimensionSettings settings)
    {
        ComboBoxHorizontalDimensionType.SelectedItem = FindType(settings.HorizontalDimensionTypeName);
        ComboBoxVerticalDimensionType.SelectedItem = FindType(settings.VerticalDimensionTypeName);
    }

    private DimensionType FindType(string name)
        => _dimensionTypes.FirstOrDefault(type => type.Name == name) ?? _dimensionTypes[0];

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (ComboBoxHorizontalDimensionType.SelectedItem is not DimensionType horizontalType
            || ComboBoxVerticalDimensionType.SelectedItem is not DimensionType verticalType)
        {
            _logger.LogWarning("Не выбран тип размера — диалог закрыт без выполнения.");
            DialogResult = false;
            return;
        }

        HorizontalDimensionType = horizontalType;
        VerticalDimensionType = verticalType;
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

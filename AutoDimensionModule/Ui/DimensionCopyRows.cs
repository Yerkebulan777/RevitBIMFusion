using AutoDimensionModule.Core;
using RevitUtils.Helpers;
using System.ComponentModel;

namespace AutoDimensionModule.Ui;

/// <summary>Строка списка целевых видов: только значения, без ViewPlan/Document.</summary>
public sealed class DimensionCopyRow : INotifyPropertyChanged
{
    private bool _selected;

    internal DimensionCopyRow(DimensionCopyTargetRow row)
    {
        Id = row.Id;
        Name = row.Name;
        Level = row.LevelName;
        Elevation = row.Elevation;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public long Id { get; }

    public string Name { get; }

    public string Level { get; }

    public double Elevation { get; }

    public string ElevationText => UnitManager.FootToWholeMm(Elevation).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " мм";

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
            {
                return;
            }

            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
        }
    }
}

using AutoDimensionModule.Core;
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
        ViewTypeName = row.ViewTypeName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public long Id { get; }

    public string Name { get; }

    public string ViewTypeName { get; }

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

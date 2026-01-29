using CommunityToolkit.Mvvm.Input;
using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SiteLayout.ViewModels;

public class SiteLayoutParametersViewModel : INotifyPropertyChanged
{
    /// <summary>
    /// Общая площадь здания [м²]
    /// </summary>
    public double TotalBuildingAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    }
    /// <summary>
    /// Высота первого этажа [мм]
    /// </summary>
    public double FirstFloorHeightMm
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    /// <summary>
    /// Высота типового этажа [мм]
    /// </summary>
    public double TypicalFloorHeightMm
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    /// <summary>
    /// Общая этажность [шт]
    /// </summary>
    public int TotalFloorsCount
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                (IncreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
                (DecreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Высота парапета [мм]
    /// </summary>
    public double ParapetHeightMm
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    /// <summary>
    /// Параметры заблокированы для редактирования
    /// </summary>
    private bool _isLocked;

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (_isLocked != value)
            {
                _isLocked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEditable));
            }
        }
    }

    /// <summary>
    /// Параметры доступны для редактирования
    /// </summary>
    public bool IsEditable => !IsLocked;

    public ICommand IncreaseFloorsCommand { get; }
    public ICommand DecreaseFloorsCommand { get; }

    public SiteLayoutParametersViewModel()
    {
        IncreaseFloorsCommand = new RelayCommand(IncreaseFloors, CanIncreaseFloors);
        DecreaseFloorsCommand = new RelayCommand(DecreaseFloors, CanDecreaseFloors);
    }

    private void IncreaseFloors()
    {
        TotalFloorsCount++;
    }

    private bool CanIncreaseFloors()
    {
        return TotalFloorsCount < 25;
    }

    private void DecreaseFloors()
    {
        TotalFloorsCount--;
    }

    private bool CanDecreaseFloors()
    {
        return TotalFloorsCount > 1;
    }

    /// <summary>
    /// Общая высота здания [мм]
    /// </summary>
    public double TotalHeightMm => ParapetHeightMm + FirstFloorHeightMm + (TypicalFloorHeightMm * (TotalFloorsCount - 1));

    public SiteLayoutParameters GetParameters()
    {
        return new SiteLayoutParameters
        {
            FirstFloorHeightMm = FirstFloorHeightMm,
            TypicalFloorHeightMm = TypicalFloorHeightMm,
            TotalFloorsCount = TotalFloorsCount,
            ParapetHeightMm = ParapetHeightMm,
            TotalBuildingAreaMeterSq = TotalBuildingAreaSqM
        };
    }

    public void LoadParameters(SiteLayoutParameters parameters)
    {
        FirstFloorHeightMm = parameters.FirstFloorHeightMm;
        TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
        TotalFloorsCount = parameters.TotalFloorsCount;
        ParapetHeightMm = parameters.ParapetHeightMm;
        TotalBuildingAreaSqM = parameters.TotalBuildingAreaMeterSq;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

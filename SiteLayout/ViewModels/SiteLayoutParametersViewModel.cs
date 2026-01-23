using CommunityToolkit.Mvvm.Input;
using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SiteLayout.ViewModels;

public class SiteLayoutParametersViewModel : INotifyPropertyChanged
{
    private double _firstFloorHeightMm;
    /// <summary>
    /// Высота первого этажа [мм]
    /// </summary>
    public double FirstFloorHeightMm
    {
        get => _firstFloorHeightMm;
        set
        {
            if (Math.Abs(_firstFloorHeightMm - value) > 0.001)
            {
                _firstFloorHeightMm = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    private double _typicalFloorHeightMm;
    /// <summary>
    /// Высота типового этажа [мм]
    /// </summary>
    public double TypicalFloorHeightMm
    {
        get => _typicalFloorHeightMm;
        set
        {
            if (Math.Abs(_typicalFloorHeightMm - value) > 0.001)
            {
                _typicalFloorHeightMm = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    private int _typicalFloorsCount;
    /// <summary>
    /// Количество типовых этажей [шт]
    /// </summary>
    public int TypicalFloorsCount
    {
        get => _typicalFloorsCount;
        set
        {
            if (_typicalFloorsCount != value)
            {
                _typicalFloorsCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                (IncreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
                (DecreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    private double _parapetHeightMm;
    /// <summary>
    /// Высота парапета [мм]
    /// </summary>
    public double ParapetHeightMm
    {
        get => _parapetHeightMm;
        set
        {
            if (Math.Abs(_parapetHeightMm - value) > 0.001)
            {
                _parapetHeightMm = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
            }
        }
    }

    private bool _deleteExistingLevels = true;
    /// <summary>
    /// Удалять существующие уровни
    /// </summary>
    public bool DeleteExistingLevels
    {
        get => _deleteExistingLevels;
        set
        {
            if (_deleteExistingLevels != value)
            {
                _deleteExistingLevels = value;
                OnPropertyChanged();
            }
        }
    }

    public ICommand IncreaseFloorsCommand { get; }
    public ICommand DecreaseFloorsCommand { get; }

    public SiteLayoutParametersViewModel()
    {
        IncreaseFloorsCommand = new RelayCommand(IncreaseFloors, CanIncreaseFloors);
        DecreaseFloorsCommand = new RelayCommand(DecreaseFloors, CanDecreaseFloors);
    }

    private void IncreaseFloors()
    {
        TypicalFloorsCount++;
    }

    private bool CanIncreaseFloors()
    {
        return TypicalFloorsCount < 25;
    }

    private void DecreaseFloors()
    {
        TypicalFloorsCount--;
    }

    private bool CanDecreaseFloors()
    {
        return TypicalFloorsCount > 1;
    }

    /// <summary>
    /// Общая высота здания [мм]
    /// </summary>
    public double TotalHeightMm => FirstFloorHeightMm + (TypicalFloorHeightMm * TypicalFloorsCount) + ParapetHeightMm;

    public SiteLayoutParameters GetParameters()
    {
        return new SiteLayoutParameters
        {
            FirstFloorHeightMm = FirstFloorHeightMm,
            TypicalFloorHeightMm = TypicalFloorHeightMm,
            TypicalFloorsCount = TypicalFloorsCount,
            ParapetHeightMm = ParapetHeightMm,
            DeleteExistingLevels = DeleteExistingLevels
        };
    }

    public void LoadParameters(SiteLayoutParameters parameters)
    {
        FirstFloorHeightMm = parameters.FirstFloorHeightMm;
        TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
        TypicalFloorsCount = parameters.TypicalFloorsCount;
        ParapetHeightMm = parameters.ParapetHeightMm;
        DeleteExistingLevels = parameters.DeleteExistingLevels;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

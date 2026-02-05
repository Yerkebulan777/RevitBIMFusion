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
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsTypicalFloorSaleableAreaValid));
                OnPropertyChanged(nameof(IsBuiltInCommercialAreaValid));
                OnPropertyChanged(nameof(IsAttachedCommercialAreaValid));
                NotifyParametersChanged();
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
            var normalizedValue = Math.Max(value, FirstFloorHeightMinValue);
            if (Math.Abs(field - normalizedValue) > 0.001)
            {
                field = normalizedValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                NotifyParametersChanged();
            }
        }
    }
    private const double FirstFloorHeightMinValue = 2500.0;

    /// <summary>
    /// Высота типового этажа [мм]
    /// </summary>
    public double TypicalFloorHeightMm
    {
        get;
        set
        {
            var normalizedValue = Math.Max(value, TypicalFloorHeightMinValue);
            if (Math.Abs(field - normalizedValue) > 0.001)
            {
                field = normalizedValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                NotifyParametersChanged();
            }
        }
    }
    private const double TypicalFloorHeightMinValue = 2500.0;

    /// <summary>
    /// Общая этажность [шт]
    /// </summary>
    public int TotalFloorsCount
    {
        get;
        set
        {
            var normalizedValue = Math.Max(value, TotalFloorsMinValue);
            if (field != normalizedValue)
            {
                field = normalizedValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                (IncreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
                (DecreaseFloorsCommand as RelayCommand)?.NotifyCanExecuteChanged();
                NotifyParametersChanged();
            }
        }
    }
    private const int TotalFloorsMinValue = 1;

    /// <summary>
    /// Высота парапета [мм]
    /// </summary>
    public double ParapetHeightMm
    {
        get;
        set
        {
            var normalizedValue = Math.Max(value, ParapetHeightMinValue);
            if (Math.Abs(field - normalizedValue) > 0.001)
            {
                field = normalizedValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalHeightMm));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                NotifyParametersChanged();
            }
        }
    }
    private const double ParapetHeightMinValue = 300.0;

    public bool IsLocked
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEditable));
            }
        }
    }

    /// <summary>
    /// Параметры доступны для редактирования
    /// </summary>
    public bool IsEditable => !IsLocked;

    public Action<SiteLayoutParameters>? ParametersChangedCallback { get; set; }

    private void NotifyParametersChanged()
    {
        ParametersChangedCallback?.Invoke(GetParameters());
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

    /// <summary>
    /// Строительный объем [м³]
    /// </summary>
    public double BuildingVolumeM3 => TotalBuildingAreaSqM * TotalHeightMm / 1000.0;

    /// <summary>
    /// Реализуемая площадь типового этажа [м²]
    /// </summary>
    public double TypicalFloorSaleableAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsTypicalFloorSaleableAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Реализуемая встроенная площадь коммерции [м²]
    /// </summary>
    public double BuiltInCommercialAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsBuiltInCommercialAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Реализуемая пристроенная площадь коммерции [м²]
    /// </summary>
    public double AttachedCommercialAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsAttachedCommercialAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Реализуемая плотность
    /// </summary>
    public double SaleableDensity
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
    /// Валидность реализуемой площади типового этажа
    /// </summary>
    public bool IsTypicalFloorSaleableAreaValid =>
        TypicalFloorSaleableAreaSqM > 0 &&
        TypicalFloorSaleableAreaSqM >= TotalBuildingAreaSqM / 3.0 &&
        TypicalFloorSaleableAreaSqM <= TotalBuildingAreaSqM;

    /// <summary>
    /// Валидность встроенной площади коммерции
    /// </summary>
    public bool IsBuiltInCommercialAreaValid =>
        BuiltInCommercialAreaSqM > 0 &&
        BuiltInCommercialAreaSqM >= TotalBuildingAreaSqM / 3.0 &&
        BuiltInCommercialAreaSqM <= TotalBuildingAreaSqM;

    /// <summary>
    /// Валидность пристроенной площади коммерции
    /// </summary>
    public bool IsAttachedCommercialAreaValid =>
        AttachedCommercialAreaSqM > 0 &&
        AttachedCommercialAreaSqM >= TotalBuildingAreaSqM / 3.0 &&
        AttachedCommercialAreaSqM <= TotalBuildingAreaSqM;

    /// <summary>
    /// Семейство создано из линий
    /// </summary>
    public bool IsCreatedFromLines
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CreationSourceText));
            }
        }
    }

    /// <summary>
    /// Текст для отображения источника создания
    /// </summary>
    public string CreationSourceText => IsCreatedFromLines
        ? "Семейство создано автоматически"
        : "Семейство создано вручную";

    public SiteLayoutParameters GetParameters()
    {
        return new SiteLayoutParameters
        {
            FirstFloorHeightMm = FirstFloorHeightMm,
            TypicalFloorHeightMm = TypicalFloorHeightMm,
            TotalFloorsCount = TotalFloorsCount,
            ParapetHeightMm = ParapetHeightMm,
            TotalBuildingAreaMeterSq = TotalBuildingAreaSqM,
            TypicalFloorSaleableAreaSqM = TypicalFloorSaleableAreaSqM,
            BuiltInCommercialAreaSqM = BuiltInCommercialAreaSqM,
            AttachedCommercialAreaSqM = AttachedCommercialAreaSqM,
            IsCreatedFromLines = IsCreatedFromLines
        };
    }

    public void LoadParameters(SiteLayoutParameters parameters)
    {
        FirstFloorHeightMm = parameters.FirstFloorHeightMm;
        TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
        TotalFloorsCount = parameters.TotalFloorsCount;
        ParapetHeightMm = parameters.ParapetHeightMm;
        TotalBuildingAreaSqM = parameters.TotalBuildingAreaMeterSq;
        TypicalFloorSaleableAreaSqM = parameters.TypicalFloorSaleableAreaSqM;
        BuiltInCommercialAreaSqM = parameters.BuiltInCommercialAreaSqM;
        AttachedCommercialAreaSqM = parameters.AttachedCommercialAreaSqM;
        IsCreatedFromLines = parameters.IsCreatedFromLines;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

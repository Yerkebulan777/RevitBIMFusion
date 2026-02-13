using CommunityToolkit.Mvvm.Input;
using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SiteLayout.ViewModels;

public class SiteLayoutParametersViewModel : INotifyPropertyChanged
{
    /// <summary>
    /// Площадь застройки (пятно здания) [м²]
    /// </summary>
    public double FootprintAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalBuildingAreaSqM));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsTypicalFloorSaleableAreaValid));
                OnPropertyChanged(nameof(IsSaleableBuiltInCommercialAreaValid));
                OnPropertyChanged(nameof(IsSaleableAttachedCommercialAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Общая площадь здания [м²] = Площадь застройки × Этажность
    /// </summary>
    public double TotalBuildingAreaSqM => FootprintAreaSqM * TotalFloorsCount;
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
                OnPropertyChanged(nameof(TotalBuildingAreaSqM));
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
    public double BuildingVolumeM3 => FootprintAreaSqM * TotalHeightMm / 1000.0;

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
    public double SaleableBuiltInCommercialAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SaleableCommercialAreaSqM));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsSaleableBuiltInCommercialAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Реализуемая пристроенная площадь коммерции [м²]
    /// </summary>
    public double SaleableAttachedCommercialAreaSqM
    {
        get;
        set
        {
            if (Math.Abs(field - value) > 0.001)
            {
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SaleableCommercialAreaSqM));
                OnPropertyChanged(nameof(BuildingVolumeM3));
                OnPropertyChanged(nameof(IsSaleableAttachedCommercialAreaValid));
                NotifyParametersChanged();
            }
        }
    }

    /// <summary>
    /// Реализуемая площадь коммерции (встроенная + пристроенная) [м²]
    /// </summary>
    public double SaleableCommercialAreaSqM => SaleableBuiltInCommercialAreaSqM + SaleableAttachedCommercialAreaSqM;

    /// <summary>
    /// Реализуемая плотность здания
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
    /// Общая плотность здания
    /// </summary>
    public double OverallDensity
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
    public bool IsTypicalFloorSaleableAreaValid => IsAreaValid(TypicalFloorSaleableAreaSqM);

    /// <summary>
    /// Валидность реализуемой встроенной площади коммерции
    /// </summary>
    public bool IsSaleableBuiltInCommercialAreaValid => IsAreaValid(SaleableBuiltInCommercialAreaSqM);

    /// <summary>
    /// Валидность реализуемой пристроенной площади коммерции
    /// </summary>
    public bool IsSaleableAttachedCommercialAreaValid => IsAreaValid(SaleableAttachedCommercialAreaSqM);

    private bool IsAreaValid(double area) =>
        area > 0 &&
        area >= FootprintAreaSqM / 3.0 &&
        area <= FootprintAreaSqM;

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
            FootprintAreaMeterSq = FootprintAreaSqM,
            TypicalFloorSaleableAreaSqM = TypicalFloorSaleableAreaSqM,
            SaleableBuiltInCommercialAreaSqM = SaleableBuiltInCommercialAreaSqM,
            SaleableAttachedCommercialAreaSqM = SaleableAttachedCommercialAreaSqM,
            IsCreatedFromLines = IsCreatedFromLines
        };
    }

    public void LoadParameters(SiteLayoutParameters parameters)
    {
        FirstFloorHeightMm = parameters.FirstFloorHeightMm;
        TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
        TotalFloorsCount = parameters.TotalFloorsCount;
        ParapetHeightMm = parameters.ParapetHeightMm;
        FootprintAreaSqM = parameters.FootprintAreaMeterSq;
        TypicalFloorSaleableAreaSqM = parameters.TypicalFloorSaleableAreaSqM;
        SaleableBuiltInCommercialAreaSqM = parameters.SaleableBuiltInCommercialAreaSqM;
        SaleableAttachedCommercialAreaSqM = parameters.SaleableAttachedCommercialAreaSqM;
        IsCreatedFromLines = parameters.IsCreatedFromLines;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

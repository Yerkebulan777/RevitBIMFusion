using CommunityToolkit.Mvvm.Input;
using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SiteLayout.ViewModels
{
    public class SiteLayoutParametersViewModel : INotifyPropertyChanged
    {
        /// <summary>
        /// Высота первого этажа [мм]
        /// </summary>
        public double FirstFloorHeightMm
        {
            get;
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeightMm)); }
        }

        /// <summary>
        /// Высота типового этажа [мм]
        /// </summary>
        public double TypicalFloorHeightMm
        {
            get;
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeightMm)); }
        }

        /// <summary>
        /// Количество типовых этажей [шт]
        /// </summary>
        public int TypicalFloorsCount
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
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeightMm)); }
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
                ParapetHeightMm = ParapetHeightMm
            };
        }

        public void LoadParameters(SiteLayoutParameters parameters)
        {
            FirstFloorHeightMm = parameters.FirstFloorHeightMm;
            TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
            TypicalFloorsCount = parameters.TypicalFloorsCount;
            ParapetHeightMm = parameters.ParapetHeightMm;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;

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
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeightMm)); }
        }

        /// <summary>
        /// Общая высота здания [мм]
        /// </summary>
        public double TotalHeightMm => FirstFloorHeightMm + (TypicalFloorHeightMm * TypicalFloorsCount);

        public SiteLayoutParameters GetParameters()
        {
            return new SiteLayoutParameters
            {
                FirstFloorHeightMm = FirstFloorHeightMm,
                TypicalFloorHeightMm = TypicalFloorHeightMm,
                TypicalFloorsCount = TypicalFloorsCount
            };
        }

        public void LoadParameters(SiteLayoutParameters parameters)
        {
            FirstFloorHeightMm = parameters.FirstFloorHeightMm;
            TypicalFloorHeightMm = parameters.TypicalFloorHeightMm;
            TypicalFloorsCount = parameters.TypicalFloorsCount;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

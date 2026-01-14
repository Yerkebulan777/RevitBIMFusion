using System.ComponentModel;
using System.Runtime.CompilerServices;
using SiteLayout.Models;

namespace SiteLayout.ViewModels
{
    public class MassParametersViewModel : INotifyPropertyChanged
    {
        private double _firstFloorHeight;
        private double _typicalFloorHeight;
        private int _typicalFloorsCount;

        public double FirstFloorHeight
        {
            get => _firstFloorHeight;
            set { _firstFloorHeight = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public double TypicalFloorHeight
        {
            get => _typicalFloorHeight;
            set { _typicalFloorHeight = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public int TypicalFloorsCount
        {
            get => _typicalFloorsCount;
            set { _typicalFloorsCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public double TotalHeight => FirstFloorHeight + (TypicalFloorHeight * TypicalFloorsCount);

        public MassParameters GetParameters()
        {
            return new MassParameters
            {
                FirstFloorHeight = FirstFloorHeight,
                TypicalFloorHeight = TypicalFloorHeight,
                TypicalFloorsCount = TypicalFloorsCount
            };
        }

        public void LoadParameters(MassParameters parameters)
        {
            FirstFloorHeight = parameters.FirstFloorHeight;
            TypicalFloorHeight = parameters.TypicalFloorHeight;
            TypicalFloorsCount = parameters.TypicalFloorsCount;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

using SiteLayout.Models;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SiteLayout.ViewModels
{
    public class SiteLayoutParametersViewModel : INotifyPropertyChanged
    {
        public double FirstFloorHeight
        {
            get;
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public double TypicalFloorHeight
        {
            get;
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public int TypicalFloorsCount
        {
            get;
            set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(TotalHeight)); }
        }

        public double TotalHeight => FirstFloorHeight + (TypicalFloorHeight * TypicalFloorsCount);

        public SiteLayoutParameters GetParameters()
        {
            return new SiteLayoutParameters
            {
                FirstFloorHeight = FirstFloorHeight,
                TypicalFloorHeight = TypicalFloorHeight,
                TypicalFloorsCount = TypicalFloorsCount
            };
        }

        public void LoadParameters(SiteLayoutParameters parameters)
        {
            FirstFloorHeight = parameters.FirstFloorHeight;
            TypicalFloorHeight = parameters.TypicalFloorHeight;
            TypicalFloorsCount = parameters.TypicalFloorsCount;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

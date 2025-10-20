using AIManager.ViewModels;
using System.Windows;

namespace AIManager.Views
{
    public partial class ModelManagementWindow : Window
    {
        public ModelManagementWindow()
        {
            InitializeComponent();

            if (DataContext is ModelManagementViewModel vm)
            {
                vm.RequestClose += (_, _) => Close();
            }
        }
    }
}

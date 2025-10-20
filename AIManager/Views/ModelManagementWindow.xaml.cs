using System.Windows;
using AIModelManager.ViewModels;

namespace AIModelManager.Views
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

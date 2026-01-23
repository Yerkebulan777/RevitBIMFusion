using AIManager.ViewModels;
using System.Windows;

using RespectUI.Controls;

namespace AIManager.Views
{
    public partial class ModelManagementWindow : FluentWindow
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

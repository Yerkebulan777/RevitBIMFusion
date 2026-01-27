using AIManager.ViewModels;
using Wpf.Ui.Controls;

namespace AIManager.Views
{
    public partial class ModelManagementWindow : FluentWindow
    {
        public ModelManagementWindow(ModelManagementViewModel viewModel)
        {
            InitializeComponent();

            DataContext = viewModel;
            viewModel.RequestClose += (_, _) => Close();
        }
    }
}

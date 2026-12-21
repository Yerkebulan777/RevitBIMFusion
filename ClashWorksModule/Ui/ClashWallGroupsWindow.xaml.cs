using System.Windows;

namespace ClashWorksModule.Ui;

public sealed partial class ClashWallGroupsWindow : Window
{
    internal ClashWallGroupsWindow(ClashWallGroupsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}

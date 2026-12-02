using System.Windows;
using System.Windows.Controls;

namespace AutoDimensionModule.Ui;

/// <summary>Окно итогов копирования с причинами пропусков и ошибок.</summary>
public sealed class DimensionCopyResultWindow : Window
{
    public DimensionCopyResultWindow(string title, IEnumerable<string> lines)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 640;
        Height = 420;
        MinWidth = 420;
        MinHeight = 240;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AutoDimensionModule;component/Ui/PluginStyles.xaml", UriKind.Relative),
        });
        SetResourceReference(StyleProperty, "PluginSurface");

        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (string line in lines)
        {
            panel.Children.Add(new TextBlock
            {
                Text = line.Length == 0 ? " " : line,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var ok = new Button
        {
            Content = "Закрыть",
            HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true,
        };

        ok.SetResourceReference(StyleProperty, "PrimaryButton");
        var footer = new Border
        {
            Child = ok,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(0, 12, 0, 0),
        };
        footer.SetResourceReference(BorderBrushProperty, "LineBrush");

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
        scroll.SetResourceReference(BackgroundProperty, SystemColors.WindowBrushKey);
        scroll.SetResourceReference(ForegroundProperty, SystemColors.WindowTextBrushKey);
        Grid.SetRow(footer, 1);
        root.Children.Add(scroll);
        root.Children.Add(footer);
        Content = root;
    }
}

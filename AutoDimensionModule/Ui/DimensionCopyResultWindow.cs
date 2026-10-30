using AutoDimensionModule.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AutoDimensionModule.Ui;

/// <summary>Окно итогов копирования: простой чёрный текст, тип строки назван словом («пропуск», «ошибка»).</summary>
public sealed class DimensionCopyResultWindow : Window
{
    public DimensionCopyResultWindow(string title, IEnumerable<ReportLine> lines, string? footer = null)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 640;
        Height = 420;
        MinWidth = 420;
        MinHeight = 240;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 15;
        Background = Brushes.White;

        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (ReportLine line in lines)
        {
            panel.Children.Add(new TextBlock
            {
                Text = line.Text.Length == 0 ? " " : line.Text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.Black,
            });
        }

        if (!string.IsNullOrEmpty(footer))
        {
            panel.Children.Add(new TextBlock { Text = footer, Margin = new Thickness(0, 12, 0, 0), Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap });
        }

        var ok = new Button
        {
            Content = "OK",
            Width = 96,
            Height = 28,
            Margin = new Thickness(16, 0, 16, 16),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true,
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
        Grid.SetRow(ok, 1);
        root.Children.Add(scroll);
        root.Children.Add(ok);
        Content = root;
    }
}

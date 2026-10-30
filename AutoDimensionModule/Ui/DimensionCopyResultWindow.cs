using AutoDimensionModule.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AutoDimensionModule.Ui;

/// <summary>Окно итогов копирования: обычный текст чёрным, пропуски оранжевым, ошибки красным.</summary>
public sealed class DimensionCopyResultWindow : Window
{
    private static readonly Brush _skippedBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x6A, 0x00));
    private static readonly Brush _errorBrush = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

    public DimensionCopyResultWindow(string title, IEnumerable<ReportLine> lines, string? footer = null)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 640;
        Height = 420;
        MinWidth = 420;
        MinHeight = 240;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        Background = Brushes.White;

        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (ReportLine line in lines)
        {
            panel.Children.Add(new TextBlock
            {
                Text = line.Text.Length == 0 ? " " : line.Text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = line.Tone switch
                {
                    ReportTone.Error => _errorBrush,
                    ReportTone.Skipped => _skippedBrush,
                    _ => Brushes.Black,
                },
                FontWeight = line.Tone == ReportTone.Normal ? FontWeights.Normal : FontWeights.SemiBold,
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

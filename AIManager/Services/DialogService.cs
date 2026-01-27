using AIManager.Models;
using AIManager.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Windows;

namespace AIManager.Services;

/// <summary>
/// Implementation of IDialogService using WPF UI windows
/// </summary>
public class DialogService : IDialogService
{
    private readonly IServiceProvider _serviceProvider;

    public DialogService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public bool ShowAddModelDialog()
    {
        var dialog = _serviceProvider.GetRequiredService<AddModelDialog>();
        SetDialogOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    public bool ShowApiKeyDialog(AIModel model)
    {
        var dialog = _serviceProvider.GetRequiredService<Func<AIModel, ApiKeyDialog>>()(model);
        SetDialogOwner(dialog);
        return dialog.ShowDialog() == true;
    }

    private static void SetDialogOwner(Window dialog)
    {
        if (Application.Current?.MainWindow != null &&
            Application.Current.MainWindow != dialog &&
            Application.Current.MainWindow.IsVisible)
        {
            dialog.Owner = Application.Current.MainWindow;
        }
    }
}

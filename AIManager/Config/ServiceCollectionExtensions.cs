using AIManager.Models;
using AIManager.Services;
using AIManager.ViewModels;
using AIManager.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
using Wpf.Ui;

namespace AIManager.Config
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Register AIManager services with dependency injection container
        /// </summary>
        public static IServiceCollection AddAIModelManager(this IServiceCollection services)
        {
            // Register the main service as singleton
            _ = services.AddSingleton<IModelManagerService, ModelManagerService>();

            // Register WPF UI services
            _ = services.AddSingleton<IWindowService, WindowService>();

            // Register dialog service
            _ = services.AddSingleton<IDialogService, DialogService>();

            // Register ViewModels
            _ = services.AddTransient<ModelManagementViewModel>();

            // Register Views
            _ = services.AddTransient<AddModelDialog>();
            _ = services.AddTransient<Func<AIModel, ApiKeyDialog>>(sp => model => new ApiKeyDialog(model));
            _ = services.AddTransient<ModelManagementWindow>();

            return services;
        }
    }
}

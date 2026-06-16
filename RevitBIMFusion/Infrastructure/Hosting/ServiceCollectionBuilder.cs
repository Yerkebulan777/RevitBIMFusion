using System.IO;
using System.Text.Json;
using ExportModule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using RevitBIMFusion.Infrastructure.Worker;
using WorkerBridge;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Hosting;

/// <summary>
/// Конфигурация WorkerBridge из appsettings.json.
/// </summary>
public sealed record WorkerBridgeConfig
{
    /// <summary>
    /// Тип исполнителя: "Production" (BimTaskExecutor) или "Mock" (MockBimTaskExecutor).
    /// По умолчанию "Production".
    /// </summary>
    public string ExecutorType { get; init; } = "Production";
}

/// <summary>
/// Собирает и конфигурирует все сервисы приложения.
/// </summary>
public static class ServiceCollectionBuilder
{
    public static IServiceProvider Build()
    {
        ServiceCollection services = new();

        services.AddSerilogLogging();

        services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

        InfraModule.RegisterServices(services);
        ExportModuleModule.RegisterServices(services);
        WorkerBridgeModule.RegisterServices(services);

        // M6: переключение исполнителя через конфиг без правки кода
        WorkerBridgeConfig config = LoadWorkerBridgeConfig();
        RegisterExecutor(services, config);

        ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("ServiceCollectionBuilder")
            .LogInformation("Service provider built successfully");

        return provider;
    }

    private static WorkerBridgeConfig LoadWorkerBridgeConfig()
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
            if (File.Exists(configPath))
            {
                string json = File.ReadAllText(configPath);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("WorkerBridge", out JsonElement bridgeSection))
                {
                    string? executorType = bridgeSection.GetProperty("ExecutorType").GetString();
                    if (!string.IsNullOrEmpty(executorType))
                    {
                        return new WorkerBridgeConfig { ExecutorType = executorType };
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Fallback на Production при битом JSON
            System.Diagnostics.Debug.WriteLine($"Failed to load WorkerBridge config: {ex.Message}");
        }

        return new WorkerBridgeConfig();
    }

    private static void RegisterExecutor(IServiceCollection services, WorkerBridgeConfig config)
    {
        switch (config.ExecutorType.ToUpperInvariant())
        {
            case "MOCK":
                services.AddSingleton<IBimTaskExecutor, MockBimTaskExecutor>();
                break;
            case "PRODUCTION":
            default:
                services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>();
                break;
        }
    }
}

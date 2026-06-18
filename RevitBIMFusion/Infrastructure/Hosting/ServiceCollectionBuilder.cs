using ExportModule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using RevitBIMFusion.Infrastructure.Worker;
using System.IO;
using System.Text.Json;
using WorkerBridge;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Hosting;

/// <summary>Конфигурация WorkerBridge.</summary>
public sealed record WorkerBridgeConfig
{
    /// <summary>Тип исполнителя: Production или Mock.</summary>
    public string ExecutorType { get; init; } = "Production";
}

/// <summary>Сборка и настройка сервисов.</summary>
public static class ServiceCollectionBuilder
{
    public static IServiceProvider Build()
    {
        ServiceCollection services = new();

        _ = services.AddSerilogLogging();

        _ = services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

        InfraModule.RegisterServices(services);
        ExportModuleModule.RegisterServices(services);
        WorkerBridgeModule.RegisterServices(services);

        // Переключение исполнителя через конфиг.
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
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("WorkerBridge", out JsonElement bridgeSection))
                {
                    string? executorType = bridgeSection.GetProperty("ExecutorType").GetString();
                    if (!string.IsNullOrEmpty(executorType))
                    {
                        return new WorkerBridgeConfig { ExecutorType = executorType! };
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Fallback на Production при битом JSON
            Console.Error.WriteLine($"Failed to load WorkerBridge config: {ex.Message}");
        }

        return new WorkerBridgeConfig();
    }

    private static void RegisterExecutor(IServiceCollection services, WorkerBridgeConfig config)
    {
        _ = config.ExecutorType.ToUpperInvariant() switch
        {
            "MOCK" => services.AddSingleton<IBimTaskExecutor, MockBimTaskExecutor>(),
            _ => services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>(),
        };
    }
}

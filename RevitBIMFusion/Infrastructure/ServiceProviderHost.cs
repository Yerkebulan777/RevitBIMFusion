using CommonUtils.Logger;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure;

public static class ServiceProviderHost
{
    private static volatile IHost? _host;
    private static readonly object SyncRoot = new();

    /// <summary>
    /// Исключенные шаблоны имен сборок, которые никогда не должны загружаться.
    /// Эти шаблоны помогают предотвратить загрузку системных, сторонних или потенциально вредоносных сборок.
    /// </summary>
    private static readonly HashSet<string> ExcludedAssemblyPatterns = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "Autodesk",
        "Microsoft",
        "WindowsBase",
        "netstandard",
        "PresentationCore",
        "PresentationFramework",
    };

    public static IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("The service host has not been started.");

    public static void Start()
    {
        StartAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    public static async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_host != null)
        {
            return;
        }

        IHost? host = default;
        try
        {
            lock (SyncRoot)
            {
                if (_host != null)
                {
                    return;
                }

                IHostBuilder builder = new HostBuilder();
                _ = builder.ConfigureServices((context, services) =>
                {
                    RegisterModules(services);
                });
                host = builder.Build();
            }

            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            _host = host; // Assign on success
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to start service host: {ex.GetType().Name} - {ex.Message}");
            //ModuleLogger.Error($"Failed to start service host: {ex.GetType().Name} - {ex.Message}");
            throw;
        }
        finally
        {
            if (_host == null && host != null)
            {
                host.Dispose();
            }
        }
    }

    public static T? GetService<T>()
    {
        return Services.GetService<T>();
    }

    public static T GetRequiredService<T>() where T : notnull
    {
        return Services.GetRequiredService<T>();
    }

    public static IServiceScope CreateScope()
    {
        return Services.CreateScope();
    }

    public static void Stop()
    {
        ModuleLogger.ClearCache();

        if (_host is null)
        {
            return;
        }

        lock (SyncRoot)
        {
            if (_host is null)
            {
                return;
            }

            try
            {
                _host.StopAsync().GetAwaiter().GetResult();
            }
            finally
            {
                _host.Dispose();
                _host = null;
            }
        }
    }

    private static void RegisterModules(IServiceCollection services)
    {
        foreach (IRevitBIMFusionModule module in DiscoverModules())
        {
            module.RegisterServices(services);
        }
    }

    private static IEnumerable<IRevitBIMFusionModule> DiscoverModules()
    {
        foreach (Type moduleType in DiscoverModuleTypes())
        {
            if (Activator.CreateInstance(moduleType) is IRevitBIMFusionModule module)
            {
                yield return module;
            }
        }
    }

    private static IEnumerable<Type> DiscoverModuleTypes()
    {
        HashSet<string?> loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(static a => !a.IsDynamic)
            .Select(a => a.GetName().Name)
            .Where(n => n is not null)
            .Select(n => n)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic))
        {
            foreach (Type type in GetModuleTypes(assembly))
            {
                yield return type;
            }
        }

        string baseDirectory = AppContext.BaseDirectory;

        foreach (string filePath in Directory.EnumerateFiles(baseDirectory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            string assemblyName = Path.GetFileNameWithoutExtension(filePath);

            if (assemblyName is not null && !loadedAssemblies.Contains(assemblyName))
            {
                if (IsAssemblySafe(assemblyName))
                {
                    Assembly? assembly = TryLoadAssembly(assemblyName);

                    if (assembly != null)
                    {
                        foreach (Type type in GetModuleTypes(assembly))
                        {
                            yield return type;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Проверяет, безопасна ли загрузка сборки на основе соглашений об именовании.
    /// </summary>
    private static bool IsAssemblySafe(string assemblyName)
    {
        if (!string.IsNullOrWhiteSpace(assemblyName))
        {
            StringComparison options = StringComparison.OrdinalIgnoreCase;

            foreach (string excludedPattern in ExcludedAssemblyPatterns)
            {
                if (assemblyName.StartsWith(excludedPattern, options))
                {
                    return false;
                }
            }
            return true;
        }

        return false;
    }


    private static Assembly? TryLoadAssembly(string assemblyName)
    {
        try
        {
            return Assembly.Load(new AssemblyName(assemblyName));
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or FileNotFoundException)
        {
            //ModuleLogger.LogWarning($"Failed to load assembly '{assemblyName}': {ex.GetType().Name} - {ex.Message}");
            Debug.WriteLine($"Failed to load assembly '{assemblyName}': {ex.GetType().Name} - {ex.Message}");
            return default;
        }
    }

    private static IEnumerable<Type> GetModuleTypes(Assembly assembly)
    {
        Type moduleType = typeof(IRevitBIMFusionModule);

        foreach (Type? type in GetLoadableTypes(assembly))
        {
            if (type is null || !moduleType.IsAssignableFrom(type) || type.IsAbstract || type.IsInterface)
            {
                continue;
            }

            yield return type;
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException)
        {
            throw;
        }
    }



}

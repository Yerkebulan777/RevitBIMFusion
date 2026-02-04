using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure.Hosting;

public static class ServiceProviderHost
{
    public static IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("The service host has not been started.");

    private static IHost? _host;
    private static readonly string[] ModuleAssemblyPrefixes =
    [
        "RevitBIMFusion",
        "CommonUtils",
        "RevitUtils",
        "Apartography",
        "SiteLayout",
        "AIAssistant",
        "AIManager",
        "AIFramework",
        "ApartmentCalculator",
        "ExampleModule",
        "ExportModule",
        "ResaveGuard",
        "Wpf.Ui",
        "Wpf.Ui.Abstractions"
    ];

    public static void Start()
    {
        try
        {
            if (_host is null)
            {
                var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings
                {
                    ContentRootPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                    DisableDefaults = true
                });

                // Logging
                builder.Services.AddSerilogLogging();
                builder.Services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

                // Services
                _ = builder.Services.AddScrutorServices();
                RegisterModules(builder.Services);

                _host = builder.Build();
                _host.Start();

                ILogger<IHost>? logger = _host.Services.GetService<ILogger<IHost>>();
                logger?.LogInformation("Service host started successfully");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to start service host: {ex}");
            _host?.Dispose();
            _host = null;
            throw;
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
        if (_host is null)
        {
            return;
        }

        try { _host.StopAsync().GetAwaiter().GetResult(); }
        finally { _host.Dispose(); _host = null; }
    }

    private static void RegisterModules(IServiceCollection services)
    {
        List<IServiceModule> modules = [.. DiscoverModules()];

        Debug.WriteLine($"Discovered {modules.Count} modules");

        foreach (IServiceModule module in modules)
        {
            Type moduleType = module.GetType();
            Debug.WriteLine($"Module: {moduleType.FullName}");
            module.RegisterServices(services);
        }
    }

    private static IEnumerable<IServiceModule> DiscoverModules()
    {
        foreach (Type moduleType in DiscoverModuleTypes())
        {
            if (Activator.CreateInstance(moduleType) is IServiceModule module)
            {
                yield return module;
            }
        }
    }

    private static IEnumerable<Type> DiscoverModuleTypes()
    {
        HashSet<string> loadedAssemblies = GetLoadedAssemblies(out string baseDirectory);
        IEnumerable<string> assemblyFiles = Directory.EnumerateFiles(baseDirectory, "*.dll", SearchOption.TopDirectoryOnly);

        // First, scan already-loaded assemblies that are from our base directory
        foreach (Type type in GetModuleTypesFromLoadedAssemblies(baseDirectory))
        {
            yield return type;
        }

        // Then, load and scan assemblies that haven't been loaded yet
        foreach (string filePath in assemblyFiles)
        {
            string? assemblyName = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                continue;
            }

            if (!IsCandidateAssembly(assemblyName))
            {
                continue;
            }

            if (loadedAssemblies.Contains(assemblyName))
            {
                continue;
            }

            Assembly? assembly = TryLoadAssembly(filePath);
            if (assembly is null)
            {
                continue;
            }

            foreach (Type type in GetModuleTypes(assembly))
            {
                yield return type;
            }
        }
    }

    private static IEnumerable<Type> GetModuleTypesFromLoadedAssemblies(string baseDirectory)
    {
        List<Type> moduleTypes = [];

        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic)
            {
                continue;
            }

            string? simpleName = asm.GetName().Name;
            if (string.IsNullOrEmpty(simpleName) || !IsCandidateAssembly(simpleName))
            {
                continue;
            }

            try
            {
                string? location = asm.Location;
                if (string.IsNullOrEmpty(location))
                {
                    continue;
                }

                string? assemblyDir = Path.GetDirectoryName(location);
                if (!string.Equals(assemblyDir, baseDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                moduleTypes.AddRange(GetModuleTypes(asm));
            }
            catch
            {
                // Skip assemblies that can't be inspected
            }
        }

        return moduleTypes;
    }

    private static bool IsCandidateAssembly(string assemblyName)
    {
        foreach (string prefix in ModuleAssemblyPrefixes)
        {
            if (assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> GetLoadedAssemblies(out string baseDirectory)
    {
        baseDirectory = Path.GetDirectoryName(typeof(ServiceProviderHost).Assembly.Location) ?? AppContext.BaseDirectory;
        HashSet<string> loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? simpleName = asm.GetName().Name;
            if (!string.IsNullOrEmpty(simpleName))
            {
                _ = loadedAssemblies.Add(simpleName);
            }
        }

        return loadedAssemblies;
    }

    private static Assembly? TryLoadAssembly(string filePath)
    {
        try { return Assembly.LoadFrom(filePath); }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or FileNotFoundException)
        { Debug.WriteLine($"Failed to load assembly '{filePath}': {ex.GetType().Name} - {ex.Message}"); return null; }
    }

    private static IEnumerable<Type> GetModuleTypes(Assembly assembly)
    {
        Type moduleType = typeof(IServiceModule);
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
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null)!; }
    }



}

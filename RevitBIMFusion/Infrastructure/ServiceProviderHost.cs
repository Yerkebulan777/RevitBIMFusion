using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure;

public static class ServiceProviderHost
{
    static int number = 0;
    private static IHost? _host;
    public static IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("The service host has not been started.");

    public static void Start()
    {
        if (number > 0)
        {
            try
            {
                if (_host is null)
                {
                    HostBuilder builder = new HostBuilder();
                    builder.ConfigureServices((context, services) =>
                    {
                        services.AddNLogLogging();
                        RegisterModules(services);
                    });

                    _host = builder.Build();
                    _host.Start();
                }
            }
            catch (Exception)
            {
                _host?.Dispose();
                _host = null;
                throw;
            }
        }

    }

    public static T? GetService<T>() => Services.GetService<T>();
    public static T GetRequiredService<T>() where T : notnull => Services.GetRequiredService<T>();
    public static IServiceScope CreateScope() => Services.CreateScope();

    public static void Stop()
    {
        if (_host is null) return;

        try { _host.StopAsync().GetAwaiter().GetResult(); }
        finally { _host.Dispose(); _host = null; }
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
        HashSet<string> loadedAssemblies = GetLoadedAssemblies(out string baseDirectory);
        IEnumerable<string> assemblyFiles = Directory.EnumerateFiles(baseDirectory, "*.dll", SearchOption.TopDirectoryOnly);

        foreach (string filePath in assemblyFiles)
        {
            string? assemblyName = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(assemblyName)) continue;
            if (loadedAssemblies.Contains(assemblyName)) continue;

            Assembly? assembly = TryLoadAssembly(assemblyName);
            if (assembly is null) continue;

            foreach (Type type in GetModuleTypes(assembly)) yield return type;
        }
    }

    private static HashSet<string> GetLoadedAssemblies(out string baseDirectory)
    {
        baseDirectory = AppContext.BaseDirectory;
        HashSet<string> loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? simpleName = asm.GetName().Name;
            if (!string.IsNullOrEmpty(simpleName))
            {
                loadedAssemblies.Add(simpleName);
            }
        }

        return loadedAssemblies;
    }

    private static Assembly? TryLoadAssembly(string assemblyName)
    {
        try { return Assembly.Load(new AssemblyName(assemblyName)); }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or FileNotFoundException)
        { Debug.WriteLine($"Failed to load assembly '{assemblyName}': {ex.GetType().Name} - {ex.Message}"); return null; }
    }

    private static IEnumerable<Type> GetModuleTypes(Assembly assembly)
    {
        Type moduleType = typeof(IRevitBIMFusionModule);
        foreach (Type? type in GetLoadableTypes(assembly))
        {
            if (type is null || !moduleType.IsAssignableFrom(type) || type.IsAbstract || type.IsInterface) continue;
            yield return type;
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null)!; }
    }
}

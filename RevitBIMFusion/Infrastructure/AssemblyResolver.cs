using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Lightweight AssemblyResolver based on Nice3point approach
/// </summary>
public sealed class AssemblyResolver : IDisposable
{
    private static readonly Lazy<AssemblyResolver> LazyInstance = new(() => new AssemblyResolver());
    private readonly Dictionary<string, Assembly> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _pluginDirectory;

    // Exclude system assemblies
    private static readonly string[] ExcludedPrefixes =
    {
        "System", "Microsoft", "mscorlib", "netstandard",
        "WindowsBase", "Presentation", "Autodesk", "RevitAPI", "AdWindows"
    };

    private AssemblyResolver()
    {
        _pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    public static AssemblyResolver Instance => LazyInstance.Value;


    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        AssemblyName assemblyName = new(args.Name);
        var simpleName = assemblyName.Name;

        if (string.IsNullOrEmpty(simpleName) || IsSystemAssembly(simpleName))
        {
            return null;
        }

        // Check cache
        if (_cache.TryGetValue(simpleName, out var cached))
        {
            return cached;
        }

        // Search in plugin directory (non-recursive for speed)
        var assemblyPath = Path.Combine(_pluginDirectory, $"{simpleName}.dll");
        if (!File.Exists(assemblyPath))
        {
            return null;
        }

        try
        {
            Assembly assembly = Assembly.LoadFrom(assemblyPath);
            _cache[simpleName] = assembly;
            return assembly;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSystemAssembly(string name)
    {
        return ExcludedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        _cache.Clear();
    }
}
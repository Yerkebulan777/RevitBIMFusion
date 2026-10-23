using System.Diagnostics;
using System.Reflection;

namespace RevitUtils.Hosting;

public static class AssemblyResolver
{
    private const string DiagnosticSourceAssemblyName = "System.Diagnostics.DiagnosticSource";
    private const string BclAsyncInterfacesAssemblyName = "Microsoft.Bcl.AsyncInterfaces";
    private const string DiAbstractionsAssemblyName = "Microsoft.Extensions.DependencyInjection.Abstractions";
    private const string LoggingAssemblyName = "Microsoft.Extensions.Logging";
    private const string LoggingAbstractionsAssemblyName = "Microsoft.Extensions.Logging.Abstractions";
    private const string UnsafeAssemblyName = "System.Runtime.CompilerServices.Unsafe";
    private const string MemoryAssemblyName = "System.Memory";
    private const string BuffersAssemblyName = "System.Buffers";


    private static readonly string[] _knownProblemAssemblies =
    [
        DiagnosticSourceAssemblyName,
        BclAsyncInterfacesAssemblyName,
        DiAbstractionsAssemblyName,
        LoggingAssemblyName,
        LoggingAbstractionsAssemblyName,
        UnsafeAssemblyName,
        MemoryAssemblyName,
        BuffersAssemblyName,
    ];

    private static int _installed;
    private static HashSet<string>? _bundledNames;

    [ThreadStatic]
    private static HashSet<string>? _resolveStack;

    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1)
        {
            return;
        }

        _bundledNames = SnapshotBundledNames();
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        ForceLoadProblematicAssemblies();
    }

    public static bool TryLoadBundled(IEnumerable<string> assemblyNames, out string? failure)
    {
        failure = null;
        string? addinDir = AddinDirectory();
        if (addinDir is null)
        {
            failure = "папка add-in неизвестна";
            return false;
        }

        foreach (string name in assemblyNames)
        {
            if (FindLoadedAssembly(name) is not null)
            {
                continue;
            }

            if (TryLoadFromAddinDirectory(addinDir, name, preferNewest: false) is null)
            {
                failure = $"не загружена сборка {name} (проверьте деплой add-in и AssemblyResolver)";
                return false;
            }
        }

        return true;
    }

    private static void ForceLoadProblematicAssemblies()
    {
        string? addinDir = AddinDirectory();
        if (addinDir is null)
        {
            return;
        }

        foreach (string name in _knownProblemAssemblies)
        {
            try
            {
                if (FindLoadedAssembly(name) is not null)
                {
                    continue;
                }

                if (TryLoadFromAddinDirectory(addinDir, name, preferNewest: true) is null)
                {
                    WriteDiagnostic($"{name} not found next to add-in, skip preload");
                }
            }
            catch (Exception ex)
            {
                WriteDiagnostic($"Failed to preload {name}: {ex.Message}");
            }
        }
    }

    public static IReadOnlyList<string> FindMissingDependencies(
        IEnumerable<string> requiredAssemblies,
        IEnumerable<string>? lazyAssemblies = null)
    {
        string? addinDir = AddinDirectory();
        if (addinDir is null)
        {
            return [];
        }

        var lazy = new HashSet<string>(lazyAssemblies ?? [], StringComparer.OrdinalIgnoreCase);
        string[] files = Directory.GetFiles(addinDir, "*.dll", SearchOption.TopDirectoryOnly);
        HashSet<string> present = new(StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            _ = present.Add(Path.GetFileNameWithoutExtension(file));
        }

        Dictionary<string, Assembly> loaded = SnapshotLoadedAssemblies();
        SortedSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in requiredAssemblies)
        {
            if (!present.Contains(name))
            {
                _ = missing.Add(name);
            }
        }

        foreach (string path in files)
        {
            string fileStem = Path.GetFileNameWithoutExtension(path);
            if (lazy.Contains(fileStem))
            {
                continue;
            }

            Assembly? assembly = loaded.TryGetValue(fileStem, out Assembly? cached) ? cached : null;
            AssemblyName name;
            if (assembly is not null)
            {
                name = assembly.GetName();
            }
            else
            {
                try
                {
                    name = AssemblyName.GetAssemblyName(path);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    _ = missing.Add(fileStem);
                    continue;
                }
            }

            if (name.GetPublicKeyToken() is not { Length: 0 })
            {
                continue;
            }

            if (name.Name is null)
            {
                continue;
            }

            if (assembly is null)
            {
                assembly = Assembly.LoadFrom(path);
                loaded[name.Name] = assembly;
            }

            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is not null
                    && !IsHostProvided(reference.Name)
                    && !present.Contains(reference.Name))
                {
                    _ = missing.Add(reference.Name);
                }
            }
        }

        return [.. missing];
    }

    private static bool IsHostProvided(string name)
    {
        return name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("RevitAPI", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("UIFramework", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AdWindows", StringComparison.OrdinalIgnoreCase)
            || name is "System" or "mscorlib" or "netstandard" or "WindowsBase" or "Accessibility";
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        if (args.Name is not { Length: > 0 } displayName || _bundledNames is null)
        {
            return null;
        }

        int comma = displayName.IndexOf(',');
        string simpleName = comma < 0 ? displayName : displayName[..comma];
        if (simpleName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)
            || !_bundledNames.Contains(simpleName))
        {
            return null;
        }

        _resolveStack ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!_resolveStack.Add(simpleName))
        {
            return null;
        }

        try
        {
            string? addinDir = AddinDirectory();
            if (addinDir is null)
            {
                return null;
            }

            bool preferNewest = Array.IndexOf(_knownProblemAssemblies, simpleName) >= 0;
            return TryLoadFromAddinDirectory(addinDir, simpleName, preferNewest);
        }
        finally
        {
            _resolveStack.Remove(simpleName);
        }
    }

    private static string? AddinDirectory() =>
        Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);

    private static HashSet<string> SnapshotBundledNames()
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        string? addinDir = AddinDirectory();
        if (addinDir is null)
        {
            return names;
        }

        foreach (string file in Directory.GetFiles(addinDir, "*.dll", SearchOption.TopDirectoryOnly))
        {
            _ = names.Add(Path.GetFileNameWithoutExtension(file));
        }

        return names;
    }

    private static Assembly? TryLoadFromAddinDirectory(string addinDir, string assemblyName, bool preferNewest)
    {
        string? bestPath = preferNewest
            ? FindNewestAssemblyPath(addinDir, assemblyName)
            : Path.Combine(addinDir, $"{assemblyName}.dll");

        if (bestPath is null || !File.Exists(bestPath))
        {
            return null;
        }

        try
        {
            var assembly = Assembly.LoadFrom(bestPath);
            WriteDiagnostic($"Resolved {assemblyName} to {bestPath} (Version: {assembly.GetName().Version})");
            return assembly;
        }
        catch (Exception ex)
        {
            WriteDiagnostic($"Failed to load {assemblyName} from {bestPath}: {ex.Message}");
            return null;
        }
    }

    private static string? FindNewestAssemblyPath(string addinDir, string assemblyName)
    {
        string[] candidates = Directory.GetFiles(addinDir, $"{assemblyName}.dll", SearchOption.TopDirectoryOnly);
        if (candidates.Length <= 1)
        {
            return candidates.Length == 0 ? null : candidates[0];
        }

        string? bestPath = null;
        Version? bestVersion = null;

        foreach (string candidate in candidates)
        {
            try
            {
                var nameInfo = AssemblyName.GetAssemblyName(candidate);
                if (bestVersion is null || nameInfo.Version > bestVersion)
                {
                    bestVersion = nameInfo.Version;
                    bestPath = candidate;
                }
            }
            catch
            {
            }
        }

        return bestPath;
    }

    private static Dictionary<string, Assembly> SnapshotLoadedAssemblies()
    {
        Dictionary<string, Assembly> loaded = new(StringComparer.OrdinalIgnoreCase);
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                string? name = assembly.GetName().Name;
                if (name is not null)
                {
                    loaded[name] = assembly;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
            }
        }

        return loaded;
    }

    [Conditional("DEBUG")]
    private static void WriteDiagnostic(string message) =>
        Console.WriteLine("[RevitBIMFusion] " + message);

    private static Assembly? FindLoadedAssembly(string name)
    {
        foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (string.Equals(a.GetName().Name, name, StringComparison.Ordinal))
                {
                    return a;
                }
            }
            catch
            {
            }
        }

        return null;
    }
}

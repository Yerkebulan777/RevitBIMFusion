using System.Reflection;

namespace RevitUtils.Hosting;

/// <summary>
/// Разрешает сборки рядом с add-in (Revit LoadFrom-контекст не ищет зависимости в папке add-in).
/// Также разруливает конфликты версий Microsoft.Extensions.* с другими add-in'ами.
/// </summary>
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

    private static readonly string[] KnownProblemAssemblies =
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

    /// <summary>Регистрирует резолвер сборок. Идемпотентно.</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        ForceLoadProblematicAssemblies();
    }

    private static void ForceLoadProblematicAssemblies()
    {
        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return;
        }

        // Ранняя загрузка повышает шанс привязки CLR к нашей версии сборки.
        foreach (string name in KnownProblemAssemblies)
        {
            try
            {
                if (FindLoadedAssembly(name) is not null)
                {
                    continue;
                }

                if (TryLoadFromAddinDirectory(addinDir, name, preferNewest: true) is null)
                {
                    Console.WriteLine($"[RevitBIMFusion] {name} not found next to add-in, skip preload");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[RevitBIMFusion] Failed to preload {name}: {ex.Message}");
            }
        }
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        var requested = new AssemblyName(args.Name);
        if (requested.Name is null
            || requested.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return null;
        }

        // WHY: Revit загружает add-in через LoadFrom — зависимости (itextsharp, BouncyCastle, …)
        // не резолвятся из папки add-in без AssemblyResolve. Без этого PDF merge падает
        // FileNotFoundException на itextsharp при живом ExportModule.dll рядом.
        bool preferNewest = Array.IndexOf(KnownProblemAssemblies, requested.Name) >= 0;
        return TryLoadFromAddinDirectory(addinDir, requested.Name, preferNewest);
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
            Console.WriteLine($"[RevitBIMFusion] Resolved {assemblyName} to {bestPath} (Version: {assembly.GetName().Version})");
            return assembly;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[RevitBIMFusion] Failed to load {assemblyName} from {bestPath}: {ex.Message}");
            return null;
        }
    }

    private static string? FindNewestAssemblyPath(string addinDir, string assemblyName)
    {
        string[] candidates = Directory.GetFiles(addinDir, $"{assemblyName}.dll", SearchOption.TopDirectoryOnly);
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
                // Повреждённый файл пропускаем.
            }
        }

        return bestPath;
    }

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
                // Повреждённую сборку пропускаем.
            }
        }

        return null;
    }
}

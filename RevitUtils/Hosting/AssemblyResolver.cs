using System.IO;
using System.Reflection;

namespace RevitUtils.Hosting;

/// <summary>Разрешает конфликты версий сборок, вызванные другими add-in'ами Revit.</summary>
public static class AssemblyResolver
{
    private const string DiagnosticSourceAssemblyName = "System.Diagnostics.DiagnosticSource";
    private const string BclAsyncInterfacesAssemblyName = "Microsoft.Bcl.AsyncInterfaces";
    private const string DiAssemblyName = "Microsoft.Extensions.DependencyInjection";
    private const string DiAbstractionsAssemblyName = "Microsoft.Extensions.DependencyInjection.Abstractions";
    private const string LoggingAssemblyName = "Microsoft.Extensions.Logging";
    private const string LoggingAbstractionsAssemblyName = "Microsoft.Extensions.Logging.Abstractions";
    private const string SystemTextJsonAssemblyName = "System.Text.Json";
    private const string UnsafeAssemblyName = "System.Runtime.CompilerServices.Unsafe";
    private const string MemoryAssemblyName = "System.Memory";
    private const string BuffersAssemblyName = "System.Buffers";
    private static readonly string[] KnownProblemAssemblies = new[]
    {
        DiagnosticSourceAssemblyName,
        BclAsyncInterfacesAssemblyName,
        DiAssemblyName,
        DiAbstractionsAssemblyName,
        LoggingAssemblyName,
        LoggingAbstractionsAssemblyName,
        SystemTextJsonAssemblyName,
        UnsafeAssemblyName,
        MemoryAssemblyName,
        BuffersAssemblyName,
    };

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

        // If an older version is already loaded into the default load context,
        // we cannot replace it on .NET Framework. Preloading our copy as early
        // as possible increases the chance that the CLR binds to our version.
        foreach (string name in KnownProblemAssemblies)
        {
            try
            {
                Assembly? already = null;
                foreach (Assembly? a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (string.Equals(a.GetName().Name, name, StringComparison.Ordinal))
                        {
                            already = a;
                            break;
                        }
                    }
                    catch
                    {
                        // ignore broken assembly
                    }
                }
                if (already != null)
                {
                    Console.WriteLine($"[RevitBIMFusion] {name} already loaded: {already.GetName().Version}");
                    continue;
                }

                string path = Path.Combine(addinDir, $"{name}.dll");
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[RevitBIMFusion] {name} not found next to add-in, skip preload");
                    continue;
                }

                var asm = Assembly.LoadFrom(path);
                Console.WriteLine($"[RevitBIMFusion] Preloaded {name} from {path} (Version: {asm.GetName().Version})");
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
        if (requested.Name is null || Array.IndexOf(KnownProblemAssemblies, requested.Name) < 0)
        {
            return null;
        }

        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return null;
        }

        // Prefer the highest available version in our folder if multiple copies exist.
        string[] candidates = Directory.GetFiles(addinDir, $"{requested.Name}.dll", SearchOption.TopDirectoryOnly);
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
                // ignore broken file
            }
        }

        if (bestPath != null && File.Exists(bestPath))
        {
            try
            {
                var assembly = Assembly.LoadFrom(bestPath);
                Console.WriteLine($"[RevitBIMFusion] Resolved {requested.Name} to {bestPath} (Version: {assembly.GetName().Version})");
                return assembly;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[RevitBIMFusion] Failed to load {requested.Name} from {bestPath}: {ex.Message}");
            }
        }

        return null;
    }
}

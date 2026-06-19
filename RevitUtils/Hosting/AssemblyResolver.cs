using System.IO;
using System.Reflection;

namespace RevitUtils.Hosting;

/// <summary>
/// Resolves assembly version conflicts caused by other Revit add-ins or
/// transitive dependency pinning that ship a different version of key
/// assemblies than what this add-in was compiled against.
/// </summary>
/// <remarks>
/// <para>
/// Several add-ins bundled with Revit (notably <c>FabricationPartBrowser</c>
/// and <c>PnIDModeler</c>) deploy a <c>System.Diagnostics.DiagnosticSource.dll</c>
/// stamped with assembly version <c>4.0.1.0</c> that does <b>not</b> define
/// <c>System.Diagnostics.ActivityTraceId</c>. When these add-ins load before
/// yours, the CLR binds their copy to your type references, and any JIT path
/// that touches <c>ActivityTraceId</c> (transitively, via
/// <c>Microsoft.Extensions.Logging</c> or <c>Microsoft.Extensions.Hosting</c>)
/// throws <see cref="System.TypeLoadException"/> at <c>OnStartup</c>.
/// </para>
/// <para>
/// Similarly, <c>Microsoft.Bcl.AsyncInterfaces</c> may be loaded at a different
/// version by another add-in. All <c>Microsoft.Extensions.*</c> packages are
/// pinned to 8.0.x across all target frameworks so that the
/// <c>Microsoft.Bcl.AsyncInterfaces</c> version is consistent and
/// <c>BuildServiceProvider()</c> does not throw <c>MissingMethodException</c>.
/// </para>
/// <para>
/// Other Revit add-ins (e.g. those shipping Microsoft.Extensions.* 5.x or 6.x)
/// may cause the CLR to bind <c>Microsoft.Extensions.DependencyInjection</c> or
/// <c>Microsoft.Extensions.DependencyInjection.Abstractions</c> to an incompatible
/// version before our add-in loads. This produces a <c>MissingMethodException</c>
/// on <c>ServiceCollectionContainerBuilderExtensions.BuildServiceProvider</c>
/// because the loaded assembly's type layout differs from what this add-in was
/// compiled against. Both assemblies are therefore included in the resolver.
/// </para>
/// <para>
/// <c>System.Runtime.CompilerServices.Unsafe</c>, <c>System.Memory</c> and
/// <c>System.Buffers</c> are included because another add-in (or Revit itself)
/// may already have an older copy of one of them loaded in the AppDomain. If
/// our compiled reference needs a newer API (e.g. the <c>Unsafe.ByteOffset</c>
/// ref-struct overload used internally by <c>Span&lt;T&gt;</c>/<c>Memory&lt;T&gt;</c>),
/// binding to the older copy throws <see cref="MissingMethodException"/> wrapped
/// in a <see cref="TypeInitializationException"/> the first time logging code
/// touches a <c>Span</c>. An assembly-level <c>App.config</c> bindingRedirect
/// does <b>not</b> fix this for a class library hosted inside Revit.exe — only
/// Revit.exe's own config is consulted for binding policy — so this resolver is
/// the only effective fix.
/// </para>
/// <para>
/// <see cref="Install"/> registers an <see cref="AppDomain.AssemblyResolve"/>
/// handler that loads this add-in's own copy of known-problem assemblies
/// whenever the CLR fails to resolve them. This is the standard escape hatch
/// for Revit add-ins.
/// </para>
/// <para>
/// The handler is idempotent — repeat calls after the first have no effect,
/// so it is safe to invoke from a static constructor, from <c>OnStartup</c>,
/// or from both.
/// </para>
/// </remarks>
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

    /// <summary>
    /// Registers a resolver that ensures the add-in's own copies of
    /// known-problem assemblies are used when the CLR cannot bind to
    /// the requested version. Idempotent.
    /// </summary>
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

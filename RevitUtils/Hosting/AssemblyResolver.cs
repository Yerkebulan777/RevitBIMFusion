using System.Collections.Generic;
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
/// Similarly, <c>Microsoft.Bcl.AsyncInterfaces</c> can be pinned to a different
/// version by transitive dependencies (e.g. <c>System.Text.Json</c> 9.x pulls
/// in <c>Microsoft.Bcl.AsyncInterfaces</c> 9.x), while
/// <c>Microsoft.Extensions.DependencyInjection</c> 3.1.32 was compiled against
/// version 1.0.0.0. On .NET Framework this version mismatch causes
/// <c>MissingMethodException</c> when JIT-compiling <c>BuildServiceProvider()</c>
/// because <c>ServiceProvider</c> implements <c>IAsyncDisposable</c> from the
/// expected version of <c>Microsoft.Bcl.AsyncInterfaces</c>.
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
    private static readonly HashSet<string> KnownProblemAssemblies = new(StringComparer.Ordinal)
    {
        DiagnosticSourceAssemblyName,
        BclAsyncInterfacesAssemblyName,
        DiAssemblyName,
        DiAbstractionsAssemblyName,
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
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        var requested = new AssemblyName(args.Name);
        if (!KnownProblemAssemblies.Contains(requested.Name))
        {
            return null;
        }

        // The add-in's deployment directory is the canonical home for our
        // assemblies. Use RevitUtils' own assembly location as the anchor —
        // it is co-deployed with the host add-in, so the target file sits
        // in the same directory regardless of which subfolder Nice3point uses.
        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return null;
        }

        string assemblyPath = Path.Combine(addinDir, $"{requested.Name}.dll");
        return File.Exists(assemblyPath) ? Assembly.LoadFrom(assemblyPath) : null;
    }
}

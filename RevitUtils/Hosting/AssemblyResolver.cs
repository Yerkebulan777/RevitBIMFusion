using System.IO;
using System.Reflection;

namespace RevitUtils.Hosting;

/// <summary>
/// Resolves assembly version conflicts caused by other Revit add-ins that ship
/// an incomplete copy of <c>System.Diagnostics.DiagnosticSource</c>.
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
/// <see cref="Install"/> registers an <see cref="AppDomain.AssemblyResolve"/>
/// handler that loads this add-in's own <c>System.Diagnostics.DiagnosticSource.dll</c>
/// (which <i>does</i> contain <c>ActivityTraceId</c>) whenever the CLR fails to
/// resolve a different version. This is the standard escape hatch for Revit
/// add-ins, and the natural place to contribute a fix upstream to
/// <see href="https://github.com/Nice3point/RevitExtensions"/>.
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
    private static int _installed;

    /// <summary>
    /// Registers a resolver that ensures the add-in's own copy of
    /// <c>System.Diagnostics.DiagnosticSource</c> is used when the CLR cannot
    /// bind to a different version. Idempotent.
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
        if (!string.Equals(requested.Name, DiagnosticSourceAssemblyName, StringComparison.Ordinal))
        {
            return null;
        }

        // The add-in's deployment directory is the canonical home for our
        // System.Diagnostics.DiagnosticSource.dll. Use RevitUtils' own
        // assembly location as the anchor — it is co-deployed with the
        // host add-in, so the target file sits one level up in the same
        // directory regardless of which subfolder Nice3point uses.
        string? addinDir = Path.GetDirectoryName(typeof(AssemblyResolver).Assembly.Location);
        if (addinDir is null)
        {
            return null;
        }

        string assemblyPath = Path.Combine(addinDir, $"{DiagnosticSourceAssemblyName}.dll");
        return File.Exists(assemblyPath) ? Assembly.LoadFrom(assemblyPath) : null;
    }
}

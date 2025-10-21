using CommonUtils.Logger;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RevitBIMFusion.Infrastructure;

public static class ServiceProviderHost
{
    private static readonly object SyncRoot = new();
    private static volatile IHost? _host;

    /// <summary>
    /// Allowed assembly name prefixes for module discovery.
    /// Only assemblies with these prefixes will be scanned for modules.
    /// </summary>
    private static readonly HashSet<string> AllowedAssemblyPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "RevitBIMFusion",
        "CommonUtils"
    };

    /// <summary>
    /// Excluded assembly name patterns that should never be loaded.
    /// These patterns help prevent loading of system, third-party, or potentially malicious assemblies.
    /// </summary>
    private static readonly HashSet<string> ExcludedAssemblyPatterns = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.",
        "Microsoft.",
        "netstandard",
        "mscorlib",
        "WindowsBase",
        "PresentationCore",
        "PresentationFramework",
        "Autodesk."
    };

    /// <summary>
    /// Flag to enable/disable digital signature validation.
    /// Set to true to enforce strong name or Authenticode signature verification.
    /// </summary>
    private const bool EnableSignatureValidation = true;

    /// <summary>
    /// Expected publisher names for signed assemblies.
    /// Only used when EnableSignatureValidation is true.
    /// </summary>
    private static readonly HashSet<string> TrustedPublishers = new(StringComparer.OrdinalIgnoreCase)
    {
        // Add your organization's certificate subject names here
        // Example: "CN=Your Company Name"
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
        HashSet<string> loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic)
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
        IEnumerable<string> assemblyFiles = Directory.EnumerateFiles(baseDirectory, "*.dll", SearchOption.TopDirectoryOnly);

        foreach (string file in assemblyFiles)
        {
            string? assemblyName = Path.GetFileNameWithoutExtension(file);
            if (assemblyName == null || loadedAssemblies.Contains(assemblyName))
            {
                continue;
            }

            // Security check: validate assembly name before loading
            if (!IsAssemblySafe(assemblyName))
            {
                Debug.WriteLine($"Skipping assembly '{assemblyName}': does not match allowed prefixes or matches excluded patterns");
                continue;
            }

            // Optional: validate digital signature
            if (EnableSignatureValidation && !IsAssemblySigned(file))
            {
                Debug.WriteLine($"Skipping assembly '{assemblyName}': signature validation failed");
                continue;
            }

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

    /// <summary>
    /// Validates whether an assembly is safe to load based on naming conventions.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly to validate.</param>
    /// <returns>True if the assembly is safe to load, false otherwise.</returns>
    private static bool IsAssemblySafe(string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        // Check if assembly matches any excluded patterns
        foreach (string excludedPattern in ExcludedAssemblyPatterns)
        {
            if (assemblyName.StartsWith(excludedPattern, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        // Check if assembly matches any allowed prefixes
        foreach (string allowedPrefix in AllowedAssemblyPrefixes)
        {
            if (assemblyName.StartsWith(allowedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Assembly doesn't match any allowed prefix
        return false;
    }

    /// <summary>
    /// Validates the digital signature of an assembly file.
    /// Checks for Authenticode signature and verifies against trusted publishers.
    /// </summary>
    /// <param name="assemblyPath">The full path to the assembly file.</param>
    /// <returns>True if the assembly has a valid signature from a trusted publisher, false otherwise.</returns>
    private static bool IsAssemblySigned(string assemblyPath)
    {
        try
        {
            // Check for Authenticode signature
            X509Certificate certificate = X509Certificate.CreateFromSignedFile(assemblyPath);
            if (certificate == null)
            {
                Debug.WriteLine($"Assembly '{Path.GetFileName(assemblyPath)}' is not signed");
                return false;
            }

            using (certificate)
            {
                X509Certificate2 cert2 = new X509Certificate2(certificate);

                // Verify certificate chain
                using (X509Chain chain = new X509Chain())
                {
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
                    chain.ChainPolicy.RevocationFlag = X509RevocationFlag.EntireChain;
                    chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

                    bool isChainValid = chain.Build(cert2);
                    if (!isChainValid)
                    {
                        Debug.WriteLine($"Assembly '{Path.GetFileName(assemblyPath)}' has invalid certificate chain");
                        return false;
                    }
                }

                // Check if publisher is trusted (if TrustedPublishers is configured)
                if (TrustedPublishers.Count > 0)
                {
                    string subject = cert2.Subject;
                    bool isTrusted = TrustedPublishers.Any(publisher =>
                        subject.IndexOf(publisher, StringComparison.OrdinalIgnoreCase) >= 0);

                    if (!isTrusted)
                    {
                        Debug.WriteLine($"Assembly '{Path.GetFileName(assemblyPath)}' signed by untrusted publisher: {subject}");
                        return false;
                    }
                }

                Debug.WriteLine($"Assembly '{Path.GetFileName(assemblyPath)}' signature validated successfully");
                return true;
            }
        }
        catch (CryptographicException ex)
        {
            Debug.WriteLine($"Assembly '{Path.GetFileName(assemblyPath)}' signature validation failed: {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unexpected error validating signature for '{Path.GetFileName(assemblyPath)}': {ex.Message}");
            return false;
        }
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

    private static IEnumerable<Type?> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types;
        }
    }
}

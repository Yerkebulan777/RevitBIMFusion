using System;
using System.Collections.Generic;
using System.IO;
using CommonUtils.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring file-based logging in
/// <c>RevitBIMFusion</c>. Replaces the previous NLog wiring with the
/// in-house <see cref="BimLogProvider"/> while keeping the same public
/// surface (<see cref="AddNLogLogging"/>) and the same on-disk behaviour.
/// </summary>
/// <remarks>
/// <para>
/// Per-module log files live in <c>~/Documents/RevitBIMFusion/{Module}.log</c>;
/// everything that doesn't match a module prefix goes to
/// <c>~/Documents/RevitBIMFusion/RevitBIMFusion.log</c>. Files roll at 10 MB
/// and on a daily boundary, with at most 31 archives retained.
/// </para>
/// <para>
/// In <c>DEBUG</c> builds, records are also written to
/// <see cref="System.Diagnostics.Debug"/> so they surface in the Visual
/// Studio debugger output — mirroring the previous NLog Debug target.
/// </para>
/// </remarks>
public static class LoggingExtensions
{
    /// <summary>List of module names that get their own log file.</summary>
    private static readonly IReadOnlyList<string> Modules = new[]
    {
        "ExportModule",
        "WorkerBridge",
    };

    private static int _unhandledHooked;

    /// <summary>
    /// Configures the in-house file logger with per-module log files.
    /// Logs are saved to <c>MyDocuments/RevitBIMFusion/{ModuleName}.log</c>;
    /// everything else goes to <c>MyDocuments/RevitBIMFusion/RevitBIMFusion.log</c>.
    /// </summary>
    public static IServiceCollection AddNLogLogging(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion");

        BimLogManager.Configure(logDir, Modules);

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
#if DEBUG
            builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
            builder.AddProvider(new BimLogProvider(BimLogManager.ResolveLogger, writeToDebug: true));
#else
            builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Information);
            builder.AddProvider(new BimLogProvider(BimLogManager.ResolveLogger, writeToDebug: false));
#endif
        });

        HookUnhandledExceptions();

        return services;
    }

    private static void HookUnhandledExceptions()
    {
        if (Interlocked.Exchange(ref _unhandledHooked, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        // GetLogger must not throw — the unhandled-exception hook is the
        // last line of defence and a logging failure here would mask the
        // original fatal. We mirror the previous NLog behaviour: try, swallow
        // any exception, then shut the manager down.
        try
        {
            IBimLegacyLogger logger = BimLogManager.GetLogger("UnhandledException");
            if (args.ExceptionObject is Exception ex)
            {
                logger.Fatal(ex, "Domain unhandled exception");
            }
            else
            {
                logger.Fatal("Domain unhandled exception: {ExceptionObject}", args.ExceptionObject);
            }
        }
        catch
        {
            // Intentionally swallowed — see comment above.
        }

        try
        {
            BimLogManager.Shutdown();
        }
        catch
        {
            // Logger already shut down; nothing more to do.
        }
    }
}

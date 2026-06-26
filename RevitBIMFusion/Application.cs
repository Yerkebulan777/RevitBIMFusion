using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Infrastructure.Ui;
using RevitUtils.Hosting;

namespace RevitBIMFusion;

public class Application : ExternalApplication
{
    // Interlocked.CompareExchange on int gives us a thread-safe, lock-free
    // "only initialize once" guard. 0 = not initialized, 1 = initialized.
    private static int _initialized;

    public override void OnStartup()
    {
        // Must run BEFORE AppServices.Initialize(): it transitively
        // resolves System.Diagnostics.ActivityTraceId via Microsoft.Extensions.*
        // hosting/logging, which fails if FabricationPartBrowser or PnIDModeler
        // have already loaded their incomplete v4.0.1.0 of DiagnosticSource.
        // Idempotent — safe even if a static constructor somewhere else also calls it.
        AssemblyResolver.Install();

        // Atomic test-and-set: only the first caller proceeds with the body.
        if (Interlocked.CompareExchange(ref _initialized, 1, 0) != 0)
        {
            return;
        }

        try
        {
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppServices.Initialize();
            RibbonPanelBuilder.Create(Application);
        }
        catch (Exception ex)
        {
            // Roll the flag back so a retry (e.g. OnShutdown → reload) can recover.
            _ = Interlocked.Exchange(ref _initialized, 0);
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }

    public override void OnShutdown()
    {
        // Only undo work that OnStartup actually did.
        if (Volatile.Read(ref _initialized) == 0)
        {
            return;
        }

        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        BimLogManager.WriteBanner($"RevitBIMFusion stopped | {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        BimLogManager.Shutdown();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        // This handler can fire on the GC thread after OnShutdown has called
        // BimLogManager.Shutdown. BimLogManager.GetLogger may then re-initialize
        // a fallback logger internally. Swallow any logging failure silently —
        // the alternative is a process crash during finalization, which is
        // strictly worse than a missing log line.
        try
        {
            ILogger<Application> logger = AppLoggerFactory.CreateLogger<Application>();
            if (args.Exception is AggregateException aggregateEx)
            {
                foreach (Exception innerEx in aggregateEx.InnerExceptions)
                {
                    logger.LogError(innerEx, "Unobserved task exception");
                }
            }
        }
        catch
        {
            // Intentionally swallowed — see comment above.
        }
        finally
        {
            args.SetObserved();
        }
    }
}

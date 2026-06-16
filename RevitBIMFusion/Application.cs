using CommonUtils.Hosting;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;
using Serilog;

namespace RevitBIMFusion;

public class Application : ExternalApplication
{
    private static bool _assemblyResolveHooked;
    private static readonly object AssemblyResolveLock = new();

    public override void OnStartup()
    {
        try
        {
            lock (AssemblyResolveLock)
            {
                if (!_assemblyResolveHooked)
                {
                    TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                    ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
                    RibbonPanelBuilder.Create(Application);
                    _assemblyResolveHooked = true;
                }
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }

    public override void OnShutdown()
    {
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        Log.CloseAndFlush();
        ServiceProviderHost.Stop();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        if (args.Exception is AggregateException aggregateEx)
        {
            foreach (Exception innerEx in aggregateEx.InnerExceptions)
            {
                Log.Error(innerEx, "Unobserved task exception");
            }
        }

        args.SetObserved();
    }
}

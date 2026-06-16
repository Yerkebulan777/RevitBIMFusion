using CommonUtils.Hosting;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;
using Serilog;
using System.Reflection;

namespace RevitBIMFusion;

public class Application : ExternalApplication
{
    public static bool AssemblyResolveHooked;
    public static readonly object AssemblyResolveLock = new();

    public override void OnStartup()
    {
        try
        {
            lock (AssemblyResolveLock)
            {
                if (!AssemblyResolveHooked)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
                    TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                    ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
                    RibbonPanelBuilder.Create(Application);
                    AssemblyResolveHooked = true;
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
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        Log.CloseAndFlush();
        ServiceProviderHost.Stop();
    }

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        return null;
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
        else if (args.Exception is Exception ex)
        {
            Log.Error(ex, "Unobserved task exception");
        }

        args.SetObserved();
    }
}

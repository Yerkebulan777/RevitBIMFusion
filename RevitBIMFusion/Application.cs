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
                    ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
                    RibbonPanelBuilder.Create(Application);
                    AssemblyResolveHooked = true;
                }
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to initialize RevitBIMFusion application.{ex.Message}");
        }
    }

    public override void OnShutdown()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        Log.CloseAndFlush();
        ServiceProviderHost.Stop();
    }

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        return null;
    }



}

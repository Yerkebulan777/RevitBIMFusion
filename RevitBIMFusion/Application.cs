using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;
using System.Reflection;
using System.Runtime.Remoting.Messaging;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    public static bool AssemblyResolveHooked;
    public static readonly object AssemblyResolveLock = new();
    public static readonly List<string> AssemblyResolveBuffer = [];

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
            AssemblyResolveBuffer.Add(ex.ToString());
            throw new InvalidOperationException($"Failed to initialize RevitBIMFusion application.{ex.Message}");
        }
    }

    public override void OnShutdown()
    {
        ServiceProviderHost.Stop();
    }

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        string requesting = args.RequestingAssembly?.FullName ?? "<unknown>";
        string message = $"AssemblyResolve: {timestamp} | Requesting='{requesting}'";

        lock (AssemblyResolveLock)
        {
            AssemblyResolveBuffer.Add(message);
        }

        return null;
    }



}

using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;
using System.Reflection;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    private ILogger? _logger;
        private static bool _assemblyResolveHooked;
    private static readonly object AssemblyResolveLock = new();

    private static readonly List<string> AssemblyResolveBuffer = new();

    public override void OnStartup()
    {
        try
        {
            HookAssemblyResolve();
            ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
            ILoggerFactory loggerFactory = ServiceProviderHost.GetRequiredService<ILoggerFactory>();
            _logger = loggerFactory.CreateLogger<Application>();
            FlushAssemblyResolveBuffer();
            RibbonPanelBuilder.Create(Application);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Ошибка при запуске: {Message}", ex.Message);
        }
    }

    public override void OnShutdown()
    {
        try
        {
            ServiceProviderHost.Stop();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Ошибка при остановке: {Message}", ex.Message);
        }
    }

    private void HookAssemblyResolve()
    {
        lock (AssemblyResolveLock)
        {
            if (_assemblyResolveHooked)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            _assemblyResolveHooked = true;
        }
    }

    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        string requesting = args.RequestingAssembly?.FullName ?? "<unknown>";
        string message = $"AssemblyResolve: {timestamp} | Name='{args.Name}' | Requesting='{requesting}'";

        lock (AssemblyResolveLock)
        {
            if (AssemblyResolveBuffer.Count -ge 100)
            {
                AssemblyResolveBuffer.RemoveAt(0);
            }

            AssemblyResolveBuffer.Add(message);
        }

        return null;
    }

    private void FlushAssemblyResolveBuffer()
    {
        if (_logger == null)
        {
            return;
        }

        lock (AssemblyResolveLock)
        {
            foreach (string entry in AssemblyResolveBuffer)
            {
                _logger.LogWarning("{Message}", entry);
            }

            AssemblyResolveBuffer.Clear();
        }
    }
}

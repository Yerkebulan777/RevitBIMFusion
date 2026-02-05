using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;
using System.Reflection;
using System.Text;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    private ILogger? _logger;
    private static bool _assemblyResolveHooked;
    private static readonly object AssemblyResolveLock = new();
    private static readonly StringBuilder ResolveBuffer = new();

    public override void OnStartup()
    {
        lock (AssemblyResolveLock)
        {
            if (!_assemblyResolveHooked)
            {
                try
                {
                    AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
                    ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
                    ILoggerFactory loggerFactory = ServiceProviderHost.GetRequiredService<ILoggerFactory>();
                    FlushAssemblyResolveBuffer(loggerFactory);
                    RibbonPanelBuilder.Create(Application);
                    _assemblyResolveHooked = true;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Ошибка при инициализации приложения!", ex);
                }
            }
        }
    }


    private Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        string requesting = args.RequestingAssembly?.FullName ?? "<unknown>";
        _ = ResolveBuffer.AppendLine($"AssemblyResolve: {timestamp} | Requesting='{requesting}'");
        return null;
    }

    private void FlushAssemblyResolveBuffer(ILoggerFactory loggerFactory)
    {
        _logger = loggerFactory?.CreateLogger<Application>();
        _logger?.LogWarning("{Message}", ResolveBuffer.ToString());
        _ = ResolveBuffer.Clear();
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



}

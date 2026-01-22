using CommonUtils.FileSystem;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Extensions.Logging;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    private static readonly Logger NLogLogger = LogManager.GetCurrentClassLogger();

    public static IServiceCollection ConfigureServices(this IServiceCollection services)
    {
        string documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDirectory = Path.Combine(documentsFolder, "RevitBIMFusion");

        PathHelper.EnsureDirectory(logDirectory);

        NLogLogger.Info($"Директория логов: {logDirectory}");

        _ = services.AddLogging(builder =>
        {
            _ = builder.AddNLog(new NLogProviderOptions
            {
                CaptureMessageTemplates = true,
                CaptureMessageProperties = true
            });
        });

        return services;
    }

    public static IServiceCollection ConfigureDataAccess(this IServiceCollection services)
    {
        // TODO: Раскомментировать после реализации UnitOfWork и Repository
        // services.AddScoped<IUnitOfWork, UnitOfWork>();
        // services.AddScoped(typeof(IRepository<>), typeof(BaseRepository<>));

        return services;
    }


}

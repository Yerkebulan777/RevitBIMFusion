using CommonUtils.FileSystem;
using Microsoft.Extensions.DependencyInjection;
using RevitBIMFusion.Infrastructure.Commands;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection ConfigureServices(this IServiceCollection services)
    {
        string documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDirectory = Path.Combine(documentsFolder, "RevitBoost");

        PathHelper.EnsureDirectory(logDirectory);

        _ = TimeSpan.FromSeconds(5);

        /*Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                Path.Combine(logDirectory, "general.log"),
                rollingInterval: RollingInterval.Day,
                flushToDiskInterval: interval,
                retainedFileCountLimit: 5,
                shared: true)
            .CreateLogger();*/

        return services
            .AddRevitCommandDispatcher()
            .RegisterRevitCommandsFromAssembly(typeof(LevelAssignmentCommandHandler).Assembly);
    }

    public static IServiceCollection ConfigureDataAccess(this IServiceCollection services)
    {
        DatabaseConfig config = DatabaseConfig.FromEnvironment();

        _ = services.AddSingleton(config);
        //services.AddScoped<IUnitOfWork, UnitOfWork>();
        //services.AddScoped(typeof(IRepository<>), typeof(BaseRepository<>));

        return services;
    }
}

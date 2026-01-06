using CommonUtils.FileSystem;
using Microsoft.Extensions.DependencyInjection;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection ConfigureServices(this IServiceCollection services)
    {
        string documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDirectory = Path.Combine(documentsFolder, "RevitBIMFusion");

        PathHelper.EnsureDirectory(logDirectory);

        return services;
    }

    public static IServiceCollection ConfigureDataAccess(this IServiceCollection services)
    {
        //services.AddScoped<IUnitOfWork, UnitOfWork>();
        //services.AddScoped(typeof(IRepository<>), typeof(BaseRepository<>));

        return services;
    }


}

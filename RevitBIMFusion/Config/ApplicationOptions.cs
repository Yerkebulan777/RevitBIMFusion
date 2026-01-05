using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RevitBIMFusion.Config
{
    public static class ApplicationOptions
    {
        /// <summary>
        /// Добавить глобальную конфигурацию AppHost
        /// </summary>
        public static void AddApplicationOptions(this IServiceCollection services)
        {
            services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);
        }
    }
}
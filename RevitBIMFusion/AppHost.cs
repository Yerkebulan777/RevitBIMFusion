using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RevitBIMFusion.Config;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion
{
    public static class AppHost
    {
        private static IHost? _host;

        public static void Start()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            HostApplicationBuilder builder = new(new HostApplicationBuilderSettings
            {
                ContentRootPath = Path.GetDirectoryName(assembly.Location),
                DisableDefaults = true
            });

            builder.Services.AddApplicationOptions();
            builder.Services.AddNLogLogging();

            _host = builder.Build();
            _host.Start();
        }

        public static void Stop()
        {
            _host?.StopAsync().GetAwaiter().GetResult();
            _host?.Dispose();
            _host = null;
        }

        public static T GetService<T>() where T : class
        {
            return _host?.Services.GetRequiredService<T>() ?? throw new InvalidOperationException($"Host not started!");
        }

        public static T? GetServiceOrDefault<T>() where T : class
        {
            return _host?.Services.GetService<T>();
        }

    }
}
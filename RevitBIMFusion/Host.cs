using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RevitBIMFusion.Config;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion
{
    public static class Host
    {
        private static IHost? _host;

        public static void Start()
        {
            HostApplicationBuilder builder = new(new HostApplicationBuilderSettings
            {
                ContentRootPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                DisableDefaults = true
            });

            builder.Services.AddApplicationOptions();

            _host = builder.Build();
            _host.Start();
        }

        public static void Stop()
        {
            _host!.StopAsync().GetAwaiter().GetResult();
        }

        public static T GetService<T>() where T : class
        {
            return _host!.Services.GetRequiredService<T>();
        }

    }
}


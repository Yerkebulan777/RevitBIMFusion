using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog.Targets;
using RevitBIMFusion;

namespace RevitBIMFusion
{
    /// <summary>
    /// Simple usage examples for logging infrastructure.
    /// </summary>
    public class UsageExamples
    {
        /// <summary>
        /// Example 1: Basic setup with default file logging.
        /// </summary>
        public void Example1_BasicSetup()
        {
            var services = new ServiceCollection();

            // Add logging with default configuration
            services.AddNLogLogging();

            // Register your services
            services.AddTransient<MyCommand>();

            // Build and use
            var serviceProvider = services.BuildServiceProvider();
            var command = serviceProvider.GetRequiredService<MyCommand>();
            command.Execute();
        }

        /// <summary>
        /// Example 2: Custom log directory.
        /// </summary>
        public void Example2_CustomLogDirectory()
        {
            var services = new ServiceCollection();

            // Logs will be in C:\MyLogs
            services.AddNLogLogging(@"C:\MyLogs");

            services.AddTransient<MyCommand>();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();
            logger.LogInformation("Application started");
        }

        /// <summary>
        /// Example 3: Custom NLog configuration (console + file).
        /// </summary>
        public void Example3_CustomConfiguration()
        {
            var services = new ServiceCollection();

            services.AddNLogLogging(config =>
            {
                // File target
                var fileTarget = new FileTarget("file")
                {
                    FileName = @"C:\Logs\app.log",
                    Layout = "${longdate} ${level} ${message}"
                };
                config.AddTarget(fileTarget);
                config.AddRule(NLog.LogLevel.Info, NLog.LogLevel.Fatal, fileTarget);

                // Console target
                var consoleTarget = new ConsoleTarget("console")
                {
                    Layout = "${time} ${level} ${message}"
                };
                config.AddTarget(consoleTarget);
                config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, consoleTarget);
            });

            var serviceProvider = services.BuildServiceProvider();
            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            logger.LogInformation("This logs to both file and console");
        }

        /// <summary>
        /// Example 4: Structured logging with parameters.
        /// </summary>
        public void Example4_StructuredLogging()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            // ✅ Good - structured, queryable
            logger.LogInformation(
                "User {UserId} created element {ElementId} in {Category}",
                12345, 67890, "Walls");

            // ❌ Bad - string concatenation
            // logger.LogInformation($"User {userId} created element {elementId}");
        }

        /// <summary>
        /// Example 5: Measuring operation duration.
        /// </summary>
        public void Example5_TimedScope()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            // Automatically logs start and end with duration
            using (((ILogger)logger).BeginTimedScope("Processing 1000 elements"))
            {
                // Your code here
                System.Threading.Thread.Sleep(500);
            }
            // Output:
            // Begin: Processing 1000 elements
            // End: Processing 1000 elements (Duration: 501ms)
        }

        /// <summary>
        /// Example 6: Exception logging.
        /// </summary>
        public void Example6_ExceptionLogging()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            try
            {
                throw new InvalidOperationException("Something went wrong");
            }
            catch (Exception ex)
            {
                // Log exception with context
                logger.LogError(ex, "Failed to process element {ElementId}", 12345);
            }
        }
    }

    /// <summary>
    /// Example service that uses dependency injection.
    /// </summary>
    public class MyCommand
    {
        private readonly ILogger<MyCommand> _logger;

        // Constructor injection - DI automatically provides logger
        public MyCommand(ILogger<MyCommand> logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public void Execute()
        {
            _logger.LogInformation("Executing command");

            try
            {
                using (((ILogger)_logger).BeginTimedScope("Command execution"))
                {
                    // Your command logic
                    _logger.LogDebug("Processing step 1");
                    System.Threading.Thread.Sleep(100);

                    _logger.LogDebug("Processing step 2");
                    System.Threading.Thread.Sleep(100);

                    _logger.LogInformation("Command completed successfully");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Command execution failed");
                throw;
            }
        }
    }
}

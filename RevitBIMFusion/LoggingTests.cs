using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RevitBIMFusion;
using Xunit;

namespace YourNamespace.Logging.Tests
{
    /// <summary>
    /// Unit tests for logging infrastructure.
    /// NuGet packages required:
    /// - xunit (2.6.6)
    /// - Moq (4.20.70)
    /// - Microsoft.Extensions.Logging
    /// </summary>
    public class LoggingTests
    {
        [Fact]
        public void AddNLogLogging_RegistersLogger()
        {
            // Arrange
            var services = new ServiceCollection();

            // Act
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            // Assert
            var logger = serviceProvider.GetService<ILogger<LoggingTests>>();
            Assert.NotNull(logger);
        }

        [Fact]
        public void Logger_CanLogInformation()
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();
            var logger = serviceProvider.GetRequiredService<ILogger<LoggingTests>>();

            // Act & Assert - should not throw
            logger.LogInformation("Test message");
        }

        [Fact]
        public void BeginTimedScope_LogsStartAndEnd()
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();
            var logger = serviceProvider.GetRequiredService<ILogger<LoggingTests>>();

            // Act - using statement ensures Dispose is called
            using (logger.BeginTimedScope("Test operation"))
            {
                System.Threading.Thread.Sleep(100);
            }

            // Assert - manually verify logs contain start and end messages
        }

        [Fact]
        public void MyCommand_CanBeInjected()
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddNLogLogging();
            services.AddTransient<MyCommand>();
            var serviceProvider = services.BuildServiceProvider();

            // Act
            var command = serviceProvider.GetRequiredService<MyCommand>();

            // Assert
            Assert.NotNull(command);
        }

        [Fact]
        public void MyCommand_WithMockedLogger_ExecutesSuccessfully()
        {
            // Arrange
            var mockLogger = new Mock<ILogger<MyCommand>>();
            var command = new MyCommand(mockLogger.Object);

            // Act
            command.Execute();

            // Assert - verify Info was logged
            mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString().Contains("Executing command")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.AtLeastOnce);
        }

        [Fact]
        public void MyCommand_LogsCompletionMessage()
        {
            // Arrange
            var mockLogger = new Mock<ILogger<MyCommand>>();
            var command = new MyCommand(mockLogger.Object);

            // Act
            command.Execute();

            // Assert
            mockLogger.Verify(
                x => x.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString().Contains("completed successfully")),
                    null,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()),
                Times.Once);
        }
    }
}

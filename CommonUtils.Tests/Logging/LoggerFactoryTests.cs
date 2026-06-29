using CommonUtils.Logging;
using Xunit;

namespace CommonUtils.Tests.Logging;

public sealed class LoggerFactoryTests
{
    [Fact]
    public void CreateLoggerReusesLoggerForType()
    {
        Assert.Same(
            LoggerFactory.CreateLogger<LoggerFactoryTests>(),
            LoggerFactory.CreateLogger<LoggerFactoryTests>());
    }
}

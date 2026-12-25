using DrawingExportModule.Core;
using Xunit;

namespace OtherModules.Tests;

public sealed class NwcSourcePathTests
{
    [Theory]
    [InlineData(@"\\server\share\01_RVT\A\Model.rvt")]
    [InlineData(@"\\server\share\01_RVT\B\Model.rvt")]
    [InlineData(@"C:\Project_отсоединено\01_RVT\Model_отсоединено.rvt")]
    [InlineData(@"B:\Project\01_RVT\Model_user.rvt")]
    public void KeepsTheActualSourceNameAndDirectory(string path) =>
        Assert.Equal(path, NwcSourcePath.RequireOriginal(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Model_отсоединено.rvt")]
    [InlineData(@"C:Model.rvt")]
    [InlineData(@"\01_RVT\Model.rvt")]
    public void NeverResolvesATitleAgainstTheWorkingDirectory(string? path) =>
        Assert.Throws<InvalidOperationException>(() => NwcSourcePath.RequireOriginal(path));
}

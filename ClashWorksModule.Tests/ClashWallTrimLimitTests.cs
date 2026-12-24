using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashWallTrimLimitTests
{
    [Theory]
    [InlineData((int)ClashWallFit.Start, 2, 1, false)]
    [InlineData((int)ClashWallFit.End, 1.5, 3, true)]
    [InlineData((int)ClashWallFit.End, -1, 3, false)]
    [InlineData((int)ClashWallFit.Top, 1, 2, false)]
    [InlineData((int)ClashWallFit.Bottom, 1, 2, false)]
    [InlineData((int)ClashWallFit.Top, 4, 1.5, true)]
    public void ChecksDepthAlongTheTrimDirection(int fit, double length, double height, bool allowed) =>
        Assert.Equal(allowed, ClashWallJoinRules.WithinTrimLimit((ClashWallFit)fit, length, height, 1.5));
}

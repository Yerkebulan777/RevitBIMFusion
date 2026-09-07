using RevitUtils.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SheetOrganizationFolderTests
{
    [Theory]
    [InlineData("АР")]
    [InlineData("КЖ")]
    [InlineData("OV")]
    [InlineData("АР???")]
    [InlineData("АР КЖ")]
    [InlineData(" Рабочие чертежи ")]
    public void FoldersWithLettersAreExportable(string folderName) =>
        Assert.False(SheetOrganizationFolder.RejectsExport(folderName));

    [Theory]
    [InlineData("???")]
    [InlineData("?")]
    [InlineData("\uFFFD\uFFFD\uFFFD")]
    [InlineData("01")]
    [InlineData("??? ???")]
    [InlineData("#Not Placed")]
    [InlineData("АР#")]
    public void FoldersWithoutLettersOrWithHashRejectExport(string folderName) =>
        Assert.True(SheetOrganizationFolder.RejectsExport(folderName));
}

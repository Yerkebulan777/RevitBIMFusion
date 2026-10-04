using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class MarkdownDocumentTests
{
    [Fact]
    public void SectionIsReplacedAndOtherSectionsStay()
    {
        MarkdownDocument document = MarkdownDocument.Parse("# T\n\n## A\n\nold\n\n### sub\n\nx\n\n## B\n\nkeep\n");

        document.SetSection("A", "new");

        Assert.Equal("# T\n\n## A\n\nnew\n\n## B\n\nkeep\n\n", document.ToString().Replace("\r\n", "\n"));
    }
}

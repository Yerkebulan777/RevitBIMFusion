using System.Text.RegularExpressions;
using Xunit;

namespace ClashWorksModule.Tests;

/// <summary>Проверка коллизий не выгружает уже загруженные связи (ClashWorksModule/AGENTS.md).</summary>
public sealed class ClashLinksStayLoadedTests
{
    // shortcut: reads ClashWorksModule text only; an unload added inside a RevitUtils helper it already calls is not seen.
    private static readonly Regex _unload = new(@"\b(Unload|UnloadLocally|UnloadUnneededLinks)\s*\(");

    [Theory]
    [InlineData("linkType.Unload(null);")]
    [InlineData("if (linkType.UnloadLocally(null))")]
    [InlineData("LinkHelper.UnloadUnneededLinks(document, required, _logger);")]
    public void UnloadCallIsCaught(string code) => Assert.Matches(_unload, code);

    [Fact]
    public void ModuleNeverUnloadsLinks()
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "RevitBIMFusion.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Solution folder not found.");
        }

        FileInfo[] sources = new DirectoryInfo(Path.Combine(root.FullName, "ClashWorksModule"))
            .GetFiles("*.cs", SearchOption.AllDirectories);

        Assert.NotEmpty(sources);
        Assert.Empty(sources.Where(file => _unload.IsMatch(File.ReadAllText(file.FullName))).Select(file => file.Name));
    }
}

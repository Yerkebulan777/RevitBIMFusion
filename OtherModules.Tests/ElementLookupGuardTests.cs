using System.Text.RegularExpressions;
using Xunit;

namespace OtherModules.Tests;

/// <summary>RevitExtensions.ToElement throws for a missing element, so a null check after it never runs.</summary>
public sealed class ElementLookupGuardTests
{
    private const string StrictCall = @"\bToElement(<[\w.]+>)?\([\w.]+\)";

    // shortcut: reads text, not syntax; misses nested parentheses in the argument and a null check made later on a variable.
    private static readonly Regex _misuse = new($@"{StrictCall}\s*(\?\?|is\b)|\w\?\s+\w+\s*=[^;]*{StrictCall};");

    [Theory]
    [InlineData("view = focused.ToElement<View>(document) ?? view;")]
    [InlineData("if (originalViewId.ToElement<View>(document) is { } original)")]
    [InlineData("View3D? view = plan.PreviewViewId?.ToElement<View3D>(document);")]
    [InlineData("Element? element = id.ToElement<Element>(document);")]
    [InlineData("ViewPlan view = viewId.ToElement<ViewPlan>(uidoc.Document)\n    ?? throw new InvalidOperationException();")]
    public void MisuseIsCaught(string code) => Assert.Matches(_misuse, code);

    [Theory]
    [InlineData("view = focused.ToElementOrDefault(document) as View ?? view;")]
    [InlineData("Element? element = id.ToElementOrDefault(document);")]
    [InlineData("created = source.Duplicate(ViewDuplicateOption.Duplicate).ToElement<View3D>(document);")]
    [InlineData("return ids.Select(id => id.ToElement<FamilySymbol>(document)!);")]
    [InlineData(".Select(filterId => filterId.ToElement<FilterElement>(document)!.Name)")]
    public void CorrectUseIsAllowed(string code) => Assert.DoesNotMatch(_misuse, code);

    [Fact]
    public void SourcesHaveNoMisuse()
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "RevitBIMFusion.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Solution folder not found.");
        }

        // The test projects are left out: the samples above are misuses on purpose.
        FileInfo[] sources = [.. root.EnumerateDirectories()
            .Where(project => !project.Name.EndsWith(".Tests", StringComparison.Ordinal) && project.EnumerateFiles("*.csproj").Any())
            .SelectMany(project => project.EnumerateFiles("*.cs", SearchOption.AllDirectories))
            .Where(file => !Path.GetRelativePath(root.FullName, file.FullName).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))];

        Assert.NotEmpty(sources);
        Assert.Empty(sources.Where(file => _misuse.IsMatch(File.ReadAllText(file.FullName))).Select(file => file.Name));
    }
}

using System.Text.RegularExpressions;
using Xunit;

namespace ClashWorksModule.Tests;

/// <summary>Кнопка и автоисправление исправляют коллизию одним кодом (ClashWorksModule/AGENTS.md).</summary>
public sealed class ClashSingleFixPathTests
{
    private static readonly Regex _declaration = new(@"^    (?:public|private|internal)\b.*?\b(\w+)\(");

    // shortcut: reads the source text only; a second implementation written without calling these methods is not seen.
    [Theory]
    [InlineData("ClashPointGeometry.cs")]
    [InlineData("ClashFocusGeometry.cs")]
    [InlineData("ClashOpeningGeometry.cs")]
    [InlineData("ClashFocusHandler.cs")]
    [InlineData("ClashWallJoinTask.cs")]
    [InlineData("ClashNeighbourSearch.cs")]
    public void ClashChecksUseOneSolidIntersection(string file)
    {
        string source = File.ReadAllText(Path.Combine(SolutionFolder.Find().FullName, "ClashWorksModule", "Revit", file));
        Assert.Contains("ClashGeometryExtractor.TryComputeSolidIntersections(", source);
        Assert.DoesNotContain("BooleanOperationsUtils.ExecuteBooleanOperation(", source);
    }

    [Theory]
    [InlineData("ClashOpeningTask.cs", @"ClashFocusHandler\.ResolutionBlocker", "TryBuildPreview")]
    [InlineData("ClashFocusHandler.cs", "CheckLayersClear", "HandleOpeningExecute, CheckResolution, ResolutionBlocker")]
    [InlineData("ClashFocusHandler.cs", "TryResolveIssuePair", "HandleOpeningPreview, HandleOpeningExecute, HandleAutoFixStep")]
    [InlineData("ClashOpeningTask.cs", "BuildPlan", "TryBuildPreview, Execute, ExecuteAutoFix")]
    [InlineData("ClashOpeningTask.cs", "ApplyPlan", "Execute, ExecuteAutoFix")]
    [InlineData("ClashOpeningTask.cs", "ExecuteOpening", "ApplyPlan")]
    [InlineData("ClashOpeningTask.cs", "ExecuteTask", "ApplyPlan")]
    [InlineData("ClashOpeningTask.cs", @"ClashWallJoinTask\.Execute", "ExecuteAutoFix")]
    [InlineData("ClashWallJoinTask.cs", "Execute", "ExecuteSingle")]
    [InlineData("ClashWallJoinTask.cs", "JoinOrTrim", "Execute")]
    public void FixStepIsCalledOnlyFrom(string file, string method, string callers)
    {
        string path = Path.Combine(SolutionFolder.Find().FullName, "ClashWorksModule", "Revit", file);
        var call = new Regex($@"(?<![\w.]){method}\(");
        var found = new List<string>();
        string current = "";
        foreach (string line in File.ReadLines(path))
        {
            if (_declaration.Match(line) is { Success: true } declaration)
            {
                current = declaration.Groups[1].Value;
            }
            else if (call.IsMatch(line))
            {
                found.Add(current);
            }
        }

        Assert.Equal(callers, string.Join(", ", found));
    }
}

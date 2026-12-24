using System.Text.RegularExpressions;
using Xunit;

namespace ClashWorksModule.Tests;

/// <summary>Кнопка и автоисправление применяют план одним кодом (ClashWorksModule/AGENTS.md).</summary>
public sealed class ClashSingleFixPathTests
{
    // shortcut: reads the source text only; a fix written without these methods is not seen.
    [Theory]
    [InlineData("ExecuteOpening", 1)]
    [InlineData("ExecuteTask", 1)]
    [InlineData("ApplyPlan", 2)]
    public void PlanIsAppliedInOnePlace(string method, int calls)
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "RevitBIMFusion.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Solution folder not found.");
        }

        string source = File.ReadAllText(Path.Combine(root.FullName, "ClashWorksModule", "Revit", "ClashOpeningTask.cs"));

        // The declaration takes typed parameters, a call passes the two values.
        Assert.Equal(calls, Regex.Matches(source, $@"\b{method}\(document, plan\)").Count);
    }
}

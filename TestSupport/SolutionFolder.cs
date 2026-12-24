namespace TestSupport;

/// <summary>The repository folder, for tests that read the source text.</summary>
internal static class SolutionFolder
{
    internal static DirectoryInfo Find()
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "RevitBIMFusion.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Solution folder not found.");
        }
        return root;
    }
}

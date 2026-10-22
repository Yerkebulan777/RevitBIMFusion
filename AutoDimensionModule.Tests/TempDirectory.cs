namespace AutoDimensionModule.Tests;

internal sealed class TempDirectory : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"RBF-Tests-{Guid.NewGuid():N}");

    internal string Create()
    {
        string directory = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        return directory;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

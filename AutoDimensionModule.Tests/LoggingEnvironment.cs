namespace CommonUtils.Logging;

// Keep LogManager tests away from the user's actual Documents directory.
internal static class Environment
{
    internal enum SpecialFolder { MyDocuments }

    internal static string GetFolderPath(SpecialFolder _) =>
        System.Environment.GetEnvironmentVariable("RBF_TEST_DOCUMENTS")
        ?? Path.Combine(Path.GetTempPath(), "RevitBIMFusion.Tests", System.Environment.ProcessId.ToString());
}

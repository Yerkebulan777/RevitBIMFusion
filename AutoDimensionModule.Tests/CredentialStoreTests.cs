using System.Runtime.Versioning;
using FamilyAutoValidator.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class CredentialStoreTests
{
    [Fact]
    [SupportedOSPlatform("windows")]
    public void SaveThenTryGetReturnsSameLoginAndPasswordWithoutPlainTextOnDisk()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        string originalPath = CredentialStore.FilePath;
        _ = Directory.CreateDirectory(directory);
        CredentialStore.FilePath = Path.Combine(directory, "FamilyManagerCredentials.xml");
        try
        {
            CredentialStore.Save("tester", "P@ss w0rd ü");

            Assert.True(CredentialStore.TryGet(out string login, out string password));
            Assert.Equal("tester", login);
            Assert.Equal("P@ss w0rd ü", password);
            Assert.DoesNotContain("P@ss", File.ReadAllText(CredentialStore.FilePath));
        }
        finally
        {
            CredentialStore.FilePath = originalPath;
            Directory.Delete(directory, recursive: true);
        }
    }
}

using CommonUtils.FileSystem;

static void Equal(string expected, string actual)
{
    if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

string sourceFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_AS\01_RVT\2443_01_02_S1_AR01_01_M3.rvt";
Equal(@"B:\001_GreenLine Garden\01_PROJECT\III_1_AS", DirectoryLocator.GetBaseExportDirectory(sourceFile));

string fallbackFile = @"D:\Models\Detached\Test.rvt";
Equal(@"D:\Models\Detached\Export", DirectoryLocator.GetBaseExportDirectory(fallbackFile));

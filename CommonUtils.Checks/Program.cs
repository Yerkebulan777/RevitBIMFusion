using CommonUtils.FileSystem;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

string colorFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_AS\01_RVT\model.rvt";
Equal(@"B:\001_GreenLine Garden\01_PROJECT\III_1_AS", DirectoryLocator.GetBaseDirectory(colorFile));
Equal(true, SectionColorResolver.IsColorEnabled(colorFile));

string monochromeFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_KG\01_RVT\model.rvt";
Equal(false, SectionColorResolver.IsColorEnabled(monochromeFile));
Equal(false, SectionColorResolver.IsColorEnabled(string.Empty));

string fallbackFile = @"D:\Models\Detached\Test.rvt";
Equal(@"D:\Models\Detached", DirectoryLocator.GetBaseDirectory(fallbackFile));

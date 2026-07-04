using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

string colorFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_AS\01_RVT\model.rvt";
Equal(@"B:\001_GreenLine Garden\01_PROJECT\III_1_AS", DirectoryLocator.GetBaseDirectory(colorFile, out _));
Equal(true, DirectoryLocator.IsColorEnabled(colorFile));

string monochromeFile = @"B:\001_GreenLine Garden\01_PROJECT\III_1_KG\01_RVT\model.rvt";
Equal(false, DirectoryLocator.IsColorEnabled(monochromeFile));
Equal(false, DirectoryLocator.IsColorEnabled(string.Empty));

string fallbackFile = @"D:\Models\Detached\Test.rvt";
Equal(@"D:\Models\Detached", DirectoryLocator.GetBaseDirectory(fallbackFile, out _));

string nestedSections = @"D:\01_AR\02_KR\Model.rvt";
Equal(@"D:\01_AR\02_KR", DirectoryLocator.GetBaseDirectory(nestedSections, out _));

string readyFile = Path.GetTempFileName();
File.WriteAllText(readyFile, "ready");
var timer = Stopwatch.StartNew();
Equal(true, FileValidator.VerifyFileWithRetry(readyFile, NullLogger.Instance));
timer.Stop();
File.Delete(readyFile);

if (timer.ElapsedMilliseconds >= 400)
{
    throw new InvalidOperationException($"Ready file verification took {timer.ElapsedMilliseconds} ms.");
}

using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

public static class StagedExport
{
    // Revit writes an export under the name it is given, so a stopped export would leave a half file
    // with a fresh timestamp. Export into a private folder first and move the finished file into place.
    public static bool Run(string outputPath, ILogger logger, Action<string, string> export)
    {
        string stagingDir = Path.Combine(Path.GetDirectoryName(outputPath)!, $".{Guid.NewGuid():N}.tmp");
        string stagedPath = Path.Combine(stagingDir, Path.GetFileName(outputPath));
        _ = Directory.CreateDirectory(stagingDir);
        try
        {
            export(stagingDir, Path.GetFileNameWithoutExtension(outputPath));
            if (!FileValidator.VerifyFileWithRetry(stagedPath, logger))
            {
                return false;
            }

            FileCleaner.MoveOver(stagedPath, outputPath);
            return true;
        }
        finally
        {
            _ = FileCleaner.TryDeleteDirectory(stagingDir, logger);
        }
    }
}

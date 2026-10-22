using CommonUtils.FileSystem;

namespace WorkerBridge.Services;

public static class TaskFilePathResolver
{
    public const string TaskFileEnvVar = "REVITBIMFUSION_TASK_FILE";

    public static bool TryResolveEnvTaskFile(out string? taskFilePath)
    {
        taskFilePath = null;

        string? candidate = Environment.GetEnvironmentVariable(TaskFileEnvVar);

        if (!string.IsNullOrWhiteSpace(candidate) && Path.IsPathRooted(candidate) && PathValidator.IsValidFilePath(candidate)
            && candidate.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
        {
            string fullPath = Path.GetFullPath(candidate);

            if (string.Equals(fullPath, candidate, StringComparison.Ordinal))
            {
                taskFilePath = fullPath;
                return true;
            }
        }

        return false;
    }
}

using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CommonUtils.FileSystem;

public static class FileAccessChecker
{
    /// <summary>
    /// Проверяет, не заблокирован ли файл другим процессом.
    /// </summary>
    public static bool IsFileWritable(string filePath, out string? reason)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            if (IsDevicePath(filePath))
            {
                reason = "Not a file path (device/COM/LPT).";
                return false;
            }

            try
            {
                using FileStream fs = new(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                reason = null;
                return true;
            }
            catch (IOException ex)
            {
                reason = $"Locked: {ex.Message}";
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                reason = $"Access denied: {ex.Message}";
                return false;
            }
        }

        throw new ArgumentException("filePath is null or whitespace.", nameof(filePath));
    }

    private static bool IsDevicePath(string filePath)
    {
        string trimmedPath = filePath.Trim();

        if (trimmedPath.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase))
        {
            trimmedPath = trimmedPath.Substring(4);
        }

        string fileName = Path.GetFileName(trimmedPath).TrimEnd(':');

        if (!string.IsNullOrEmpty(fileName))
        {
            return fileName.Equals("CON", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("NUL", StringComparison.OrdinalIgnoreCase)
                && (fileName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    /// <summary>
    /// Проверяет наличие прав записи в директорию.
    /// </summary>
    public static bool HasWriteAccess(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new ArgumentException("directoryPath is null or whitespace.", nameof(directoryPath));
        }

        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();

            WindowsPrincipal principal = new(identity);
            DirectoryInfo dirInfo = new(directoryPath);

            DirectorySecurity security = dirInfo.GetAccessControl();
            AuthorizationRuleCollection rules = security.GetAccessRules(true, true, typeof(NTAccount));

            foreach (FileSystemAccessRule rule in rules)
            {
                bool isAllowed = rule.AccessControlType == AccessControlType.Allow;
                bool hasWrite = (rule.FileSystemRights & FileSystemRights.WriteData) != 0;

                if (isAllowed && hasWrite && principal.IsInRole(rule.IdentityReference.Value))
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }



}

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

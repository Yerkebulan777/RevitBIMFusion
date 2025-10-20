using CommonUtils.FileSystem;

namespace CommonUtils;

[Obsolete("Use CommonUtils.FileSystem.ExplorerWindowService instead.", false)]
public static class ExplorerFolderManager
{
    public static void OpenFolder(string directoryPath)
    {
        ExplorerWindowService.OpenFolder(directoryPath);
    }
}

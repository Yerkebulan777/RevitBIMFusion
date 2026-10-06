using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FileCleanerTests
{
    [Fact]
    public void TryDeleteDirectoryDeletesUnlockedDirectory()
    {
        string directory = CreateTemporaryDirectory();
        var logger = new TestLogger();

        bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

        Assert.True(deleted);
        Assert.False(Directory.Exists(directory));
    }

    // Сбой удаления на любой ОС: по пути лежит файл, а не папка. Не бросает — false и предупреждение, файл на месте.
    [Fact]
    public void TryDeleteDirectoryLogsWarningWhenDeleteFails()
    {
        string directory = CreateTemporaryDirectory();
        string filePath = Path.Combine(directory, "not-a-directory.tmp");
        File.WriteAllText(filePath, "x");
        var logger = new TestLogger();

        try
        {
            bool deleted = FileCleaner.TryDeleteDirectory(filePath, logger);

            Assert.False(deleted);
            Assert.True(File.Exists(filePath));
            Assert.Contains(LogLevel.Warning, logger.Levels);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Открытый на чтение файл: Windows не даёт удалить папку — false и предупреждение.
    // POSIX удаляет запись каталога и при открытом файле — папка удаляется без предупреждений.
    [Fact]
    public void TryDeleteDirectoryLogsWarningWhenChildFileIsLocked()
    {
        string directory = CreateTemporaryDirectory();
        string filePath = Path.Combine(directory, "locked.jpg");
        File.WriteAllText(filePath, "image");
        var logger = new TestLogger();

        try
        {
            using var lockStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

            bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

            AssertBlockedOnlyOnWindows(deleted, directory, logger);
        }
        finally
        {
            DeleteIfExists(directory);
        }
    }

    // ReadOnly-файл: на Windows папка не удаляется — false и предупреждение, без исключения. В POSIX атрибут удалению не мешает.
    [Fact]
    public void TryDeleteDirectoryDoesNotThrowWhenChildIsReadOnly()
    {
        string directory = CreateTemporaryDirectory();
        string filePath = Path.Combine(directory, "readonly.tmp");
        File.WriteAllText(filePath, "x");
        File.SetAttributes(filePath, FileAttributes.ReadOnly);
        var logger = new TestLogger();

        try
        {
            bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

            AssertBlockedOnlyOnWindows(deleted, directory, logger);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.SetAttributes(filePath, FileAttributes.Normal);
            }

            DeleteIfExists(directory);
        }
    }

    // Windows не удаляет папку с открытым или ReadOnly-файлом; в POSIX ни то ни другое удалению не мешает.
    private static void AssertBlockedOnlyOnWindows(bool deleted, string directory, TestLogger logger)
    {
        bool blocked = OperatingSystem.IsWindows();
        Assert.Equal(!blocked, deleted);
        Assert.Equal(blocked, Directory.Exists(directory));
        Assert.Equal(blocked, logger.Levels.Contains(LogLevel.Warning));
    }

    private static void DeleteIfExists(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        return directory;
    }
}

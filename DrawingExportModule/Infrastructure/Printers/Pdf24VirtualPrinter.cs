using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Diagnostics;

namespace DrawingExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter
{
    private const string ServiceRoot = @"SOFTWARE\PDF24\Services\";
    private const string OwnerPidValue = "RbfOwnerPid";
    private static readonly ILogger _logger = LoggerFactory.CreateLogger("DrawingExportModule.Infrastructure.Printers.VirtualPrinterBase");
    private static readonly string[] _managedValues =
    [
        "Handler", "AutoSaveDir", "AutoSaveShowProgress", "AutoSaveOverwriteFile", "AutoSaveUseFileChooser",
        "AutoSaveOpenDir", "AutoSaveProfile", "AutoSaveFilename", "ShellCmd", "AutoSaveUseFileCmd", OwnerPidValue,
    ];

    private Dictionary<string, (object Value, RegistryValueKind Kind)>? _original;

    public string VirtualPrinterName { get; }
    internal string RegistryPath { get; }

    private Pdf24VirtualPrinter(string virtualPrinterName, string serviceName)
    {
        VirtualPrinterName = virtualPrinterName;
        RegistryPath = ServiceRoot + serviceName;
    }

    internal static Pdf24VirtualPrinter Standard() => new("PDF24", serviceName: "PDF");

    internal static Pdf24VirtualPrinter Numbered(string virtualPrinterName) => new(virtualPrinterName, virtualPrinterName);


    public void Initialize(string outputDirectory)
    {
        using RegistryKey key = OpenKeyOrThrow(RegistryPath);

        _original ??= key.GetValue("AutoSaveDir") is string stale && IsUnderTemp(stale)
            ? []
            : _managedValues
                .Where(name => key.GetValue(name) is not null)
                .ToDictionary(name => name, name => (key.GetValue(name)!, key.GetValueKind(name)));

        key.SetValue("Handler", "autoSave");
        key.SetValue("AutoSaveDir", outputDirectory);
        key.SetValue("AutoSaveShowProgress", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOverwriteFile", 1, RegistryValueKind.DWord);
        key.SetValue("AutoSaveUseFileChooser", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOpenDir", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveProfile", "default/medium");
        key.SetValue("AutoSaveFilename", "$fileName");
        key.SetValue(OwnerPidValue, Process.GetCurrentProcess().Id, RegistryValueKind.DWord);

        _logger.LogInformation("Configured {Printer} for export: outputDir={Dir}", VirtualPrinterName, outputDirectory);
    }


    public void ResetToDefaults()
    {
        if (_original is null)
        {
            return;
        }

        using RegistryKey key = OpenKeyOrThrow(RegistryPath);

        foreach (string name in _managedValues)
        {
            if (_original.TryGetValue(name, out (object Value, RegistryValueKind Kind) saved))
            {
                key.SetValue(name, saved.Value, saved.Kind);
            }
            else
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }

        _original = null;
    }


    internal static void RestoreAbandoned(ILogger logger)
    {
        try
        {
            using RegistryKey? root = Registry.CurrentUser.OpenSubKey(ServiceRoot.TrimEnd('\\'));
            if (root is null)
            {
                return;
            }

            foreach (string service in root.GetSubKeyNames())
            {
                using RegistryKey? key = root.OpenSubKey(service, writable: true);
                if (key?.GetValue("AutoSaveDir") is not string autoSaveDir
                    || !IsUnderTemp(autoSaveDir)
                    || IsActive(key, autoSaveDir))
                {
                    continue;
                }

                foreach (string name in _managedValues)
                {
                    key.DeleteValue(name, throwOnMissingValue: false);
                }

                logger.LogWarning("PDF24 profile reset after an interrupted export: {Service}", service);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            logger.LogWarning(ex, "PDF24 profile cleanup failed");
        }
    }


    private static bool IsActive(RegistryKey key, string autoSaveDir)
    {
        if (key.GetValue(OwnerPidValue) is int pid)
        {
            return IsProcessAlive(pid);
        }

        // Profiles written before the pid marker existed: a live export still owns its temp dir.
        return Directory.Exists(autoSaveDir);
    }


    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true;
        }
    }


    private static RegistryKey OpenKeyOrThrow(string path)
    {
        try
        {
            return Registry.CurrentUser.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree)
                ?? throw new IOException("The registry operation returned no key.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Registry path not accessible: {path}", ex);
        }
    }

    private static bool IsUnderTemp(string path)
    {
        try
        {
            string temp = Path.GetFullPath(Path.GetTempPath())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            return Path.GetFullPath(path).StartsWith(temp, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

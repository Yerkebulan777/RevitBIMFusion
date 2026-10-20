using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DrawingExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter : VirtualPrinterBase
{
    private const string ServiceRoot = @"SOFTWARE\PDF24\Services\";
    // Значения, которые Initialize/ResetToDefaults трогают: Reset возвращает их к виду до экспорта.
    private static readonly string[] _managedValues =
    [
        "Handler", "AutoSaveDir", "AutoSaveShowProgress", "AutoSaveOverwriteFile", "AutoSaveUseFileChooser",
        "AutoSaveOpenDir", "AutoSaveProfile", "AutoSaveFilename", "ShellCmd", "AutoSaveUseFileCmd",
    ];

    private Dictionary<string, (object Value, RegistryValueKind Kind)>? _original;

    public override string VirtualPrinterName { get; }
    internal string RegistryPath { get; }

    private Pdf24VirtualPrinter(string virtualPrinterName, string serviceName)
    {
        VirtualPrinterName = virtualPrinterName;
        RegistryPath = ServiceRoot + serviceName;
    }

    /// <summary>Принтер по умолчанию — PDF24 регистрирует его сервис как "PDF", а не "PDF24".</summary>
    internal static Pdf24VirtualPrinter Standard() => new("PDF24", serviceName: "PDF");

    /// <summary>Дополнительный принтер (PDF24-1, PDF24-2, ...) — сервис называется так же, как сам принтер.</summary>
    internal static Pdf24VirtualPrinter Numbered(string virtualPrinterName) => new(virtualPrinterName, virtualPrinterName);


    public override void Initialize(string outputDirectory)
    {
        using RegistryKey key = OpenKeyOrThrow(RegistryPath);

        // shortcut: снимок живёт в объекте — после падения процесса до Reset прежние значения не вернуть.
        _original ??= _managedValues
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

        _logger.LogInformation("Configured {Printer} for export: outputDir={Dir}", VirtualPrinterName, outputDirectory);
    }


    public override void ResetToDefaults()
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



}

using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using RevitUtils.Commands;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Маркер типа экспорта для типизированной тестовой команды.</summary>
public interface IExportTypeMarker
{
    /// <summary>Тип экспорта, который выполнит тестовая команда.</summary>
    public ExportType Type { get; }
}

public readonly struct PdfMarker : IExportTypeMarker
{
    public ExportType Type => ExportType.Pdf;
}

public readonly struct DwgMarker : IExportTypeMarker
{
    public ExportType Type => ExportType.Dwg;
}

public readonly struct NwcMarker : IExportTypeMarker
{
    public ExportType Type => ExportType.Nwc;
}

public readonly struct IfcMarker : IExportTypeMarker
{
    public ExportType Type => ExportType.Ifc;
}

public readonly struct DataMarker : IExportTypeMarker
{
    public ExportType Type => ExportType.Data;
}

/// <summary>Тестовый хендлер: спрашивает .rvt у пользователя, формирует временный TaskFile
/// и делегирует в боевой <see cref="WorkerCommandHandler"/> без изменения алгоритма.</summary>
public sealed class TestExportCommandHandler<TMarker>(
        WorkerCommandHandler worker,
        ILogger<TestExportCommandHandler<TMarker>> logger)
    : IApplicationCommandHandler
    where TMarker : struct, IExportTypeMarker
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        ExportType exportType = default(TMarker).Type;

        if (!TryPromptForRevitFile(exportType, out string? revitFilePath))
        {
            message = "Cancelled: no RVT file selected.";
            logger.LogInformation(message);
            return Result.Cancelled;
        }

        string taskFilePath = TaskFileBuilder.Build(revitFilePath!, exportType);
        logger.LogInformation("Test {ExportType}: task={TaskPath}, rvt={RvtPath}",
            exportType, taskFilePath, PathNormalizer.SanitizeForLog(revitFilePath!));

        // isHeadless:false — Revit не закрывается, документ остаётся открытым.
        return worker.Execute(commandData.Application, taskFilePath, isHeadless: false, out message);
    }


    private static bool TryPromptForRevitFile(ExportType exportType, out string? revitFilePath)
    {
        revitFilePath = null;

        if (!Environment.UserInteractive)
        {
            return false;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"Select Revit File to test {exportType} export",
            Filter = "Revit Files (*.rvt)|*.rvt",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (true == dialog.ShowDialog() && PathValidator.IsValidFilePath(dialog.FileName))
        {
            revitFilePath = dialog.FileName;
            return true;
        }

        return false;
    }
}

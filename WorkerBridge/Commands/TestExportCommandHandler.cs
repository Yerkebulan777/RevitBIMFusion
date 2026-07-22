using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using RevitUtils.Commands;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Тестовый хендлер: выбирает формат и .rvt, формирует временный TaskFile
/// и делегирует в боевой <see cref="WorkerCommandHandler"/> без изменения алгоритма.</summary>
public sealed class TestExportCommandHandler(
        WorkerCommandHandler worker,
        ILogger<TestExportCommandHandler> logger)
    : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (!TryPromptExportType(out ExportType exportType))
        {
            message = "Cancelled: no export format selected.";
            logger.LogInformation(message);
            return Result.Cancelled;
        }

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


    private static bool TryPromptExportType(out ExportType exportType)
    {
        exportType = default;

        if (!Environment.UserInteractive)
        {
            return false;
        }

        TaskDialog main = new("Test Export")
        {
            MainInstruction = "Select export format",
            CommonButtons = TaskDialogCommonButtons.Cancel,
        };
        main.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "PDF");
        main.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "DWG");
        main.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "NWC");
        main.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "IFC / DATA…");

        return main.Show() switch
        {
            TaskDialogResult.CommandLink1 => Set(ExportType.Pdf, out exportType),
            TaskDialogResult.CommandLink2 => Set(ExportType.Dwg, out exportType),
            TaskDialogResult.CommandLink3 => Set(ExportType.Nwc, out exportType),
            TaskDialogResult.CommandLink4 => TryPromptSecondaryExportType(out exportType),
            _ => false,
        };
    }


    private static bool TryPromptSecondaryExportType(out ExportType exportType)
    {
        exportType = default;

        TaskDialog secondary = new("Test Export")
        {
            MainInstruction = "Select additional format",
            CommonButtons = TaskDialogCommonButtons.Cancel,
        };
        secondary.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "IFC");
        secondary.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "DATA");

        return secondary.Show() switch
        {
            TaskDialogResult.CommandLink1 => Set(ExportType.Ifc, out exportType),
            TaskDialogResult.CommandLink2 => Set(ExportType.Data, out exportType),
            _ => false,
        };
    }


    private static bool Set(ExportType value, out ExportType exportType)
    {
        exportType = value;
        return true;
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

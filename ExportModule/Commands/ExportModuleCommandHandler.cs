using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class ExportModuleCommandHandler(ILoggerFactory loggerFactory) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument uidoc = CommandContext.UiApplication.ActiveUIDocument;

        if (uidoc?.Document == null)
        {
            message = "Нет активного документа";
            return Result.Failed;
        }

        Document doc = uidoc.Document;

        if (doc.IsModified && string.IsNullOrEmpty(doc.PathName))
        {
            _ = TaskDialog.Show("Предупреждение", "Документ не сохранен. Пожалуйста, сохраните документ перед экспортом.");
            return Result.Cancelled;
        }

        ExportCoordinator exportCoordinator = new(loggerFactory.CreateLogger<ExportCoordinator>());
        ExportRequest request = ExportRequest.FromDocument(doc);

        TaskDialog dialog = new("Выбор форматов экспорта")
        {
            MainInstruction = "Выберите форматы для экспорта:",
            MainContent = "Какие форматы вы хотите экспортировать?",
            CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
            DefaultButton = TaskDialogResult.Ok
        };

        if (dialog.Show() != TaskDialogResult.Ok)
        {
            return Result.Cancelled;
        }

        ExportConfiguration exportConfig = new()
        {
            ExportPdf = true,
            ExportDwg = true,
            ExportNwc = true,
            StopOnFirstError = false
        };

        List<ExportResult> results = [];

        if (exportConfig.ExportPdf)
            results.Add(exportCoordinator.Export(uidoc, ExportType.Pdf, request));
        if (exportConfig.ExportDwg)
            results.Add(exportCoordinator.Export(uidoc, ExportType.Dwg, request));
        if (exportConfig.ExportNwc)
            results.Add(exportCoordinator.Export(uidoc, ExportType.Nwc, request));

        int successCount = results.Count(r => r.IsSuccess);
        int failureCount = results.Count(r => !r.IsSuccess);

        string resultMessage = $"Экспорт завершен:\nУспешно: {successCount}\nОшибок: {failureCount}";
        if (failureCount > 0)
        {
            resultMessage += "\n\nОшибки:\n";
            foreach (ExportResult failure in results.Where(r => !r.IsSuccess))
                resultMessage += $"- {failure.Message}\n";
        }

        _ = TaskDialog.Show("Результат экспорта", resultMessage);

        if (successCount > 0 && request.OpenFolderAfterExport)
        {
            ExportResult? successfulResult = results.FirstOrDefault(r => r.IsSuccess);
            if (successfulResult != null)
            {
                string? targetDirectory = Path.GetDirectoryName(successfulResult.OutputPath);
                if (!string.IsNullOrEmpty(targetDirectory) && Directory.Exists(targetDirectory))
                    ExplorerWindowService.OpenFolder(targetDirectory);
            }
        }

        message = successCount > 0 ? $"Экспортировано: {successCount}" : "Экспорт не выполнен";
        return successCount > 0 ? Result.Succeeded : Result.Failed;
    }
}

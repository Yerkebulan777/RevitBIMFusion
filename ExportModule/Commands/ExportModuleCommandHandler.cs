using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class ExportModuleCommandHandler(ExportCoordinator exportCoordinator, ILogger<ExportModuleCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument uidoc = context.UiDocument;

        if (uidoc?.Document == null)
        {
            message = "Нет активного документа";
            return Result.Failed;
        }

        Document doc = uidoc.Document;

        if (doc.IsModified && string.IsNullOrEmpty(doc.PathName))
        {
            logger.LogWarning("Export cancelled: document is not saved");
            message = "Документ не сохранен. Экспорт отменён.";
            return Result.Cancelled;
        }

        ExportRequest request = ExportRequest.FromDocument(doc);

        // Все доступные форматы экспортируются последовательно
        // (в боевом режиме конфигурация задаётся через TaskFile.options)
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
        int failureCount = results.Count - successCount;

        message = successCount > 0
            ? $"Экспортировано: {successCount}, ошибок: {failureCount}"
            : "Экспорт не выполнен";

        logger.LogInformation("Export completed: {SuccessCount} succeeded, {FailureCount} failed", successCount, failureCount);

        if (failureCount > 0)
        {
            foreach (ExportResult failure in results.Where(r => !r.IsSuccess))
                logger.LogWarning("Export failure: {Message}", failure.Message);
        }

        return successCount > 0 ? Result.Succeeded : Result.Failed;
    }
}

using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using ProjectParametersExportModule.Models;
using ProjectParametersExportModule.Services;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

/// <summary>Экспортирует общие параметры активного проекта в ФОП Revit.</summary>
public sealed class ProjectParametersExportHandler(
    ProjectParameterFopExporter exporter,
    ILogger<ProjectParametersExportHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uiDocument = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uiDocument is null)
        {
            message = "Нет активного UI-документа.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        LogManager.Initialize(uiDocument.Document.Title, "FOP");

        var dialog = new SaveFileDialog
        {
            Filter = "ФОП Revit (*.txt)|*.txt",
            FileName = "Project_Shared_Parameters.txt",
            Title = "Экспорт общих параметров проекта",
        };

        if (dialog.ShowDialog() != true)
        {
            message = "Отменено пользователем.";
            return Result.Cancelled;
        }

        ProjectParameterExportResult result = exporter.Export(
            uiDocument.Document,
            commandData.Application.Application,
            dialog.FileName);

        _ = TaskDialog.Show("Экспорт ФОП", $"Экспорт завершён. Параметров: {result.ExportedCount}\nФайл: {result.FilePath}");
        message = string.Empty;
        return Result.Succeeded;
    }
}

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

/// <summary>
/// Открывает `.rvt` отсоединённым с аудитом и пересохраняет его как новую центральную модель со сжатием.
/// </summary>
public sealed class DocumentResaver(ILogger<DocumentResaver> logger)
{
    public ResultFile Resave(UIApplication application, string revitFilePath)
    {
        using var dialogMonitor = new RevitDialogMonitor(application, logger);

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(revitFilePath);

        // OpenDocumentFile вместо OpenAndActivateDocument: пересохранение не обращается к видам,
        // активировать документ в UI не требуется. Вызов синхронный — документ загружен полностью,
        // поэтому ожидание перед SaveAs не нужно.
        Document document = application.Application.OpenDocumentFile(modelPath, RevitFileHelper.CreateAuditDetachOptions());

        bool isWorkshared = document.IsWorkshared;

        logger.LogInformation("Opened detached (workshared={Workshared}): {Path}",
            isWorkshared,
            PathNormalizer.SanitizeForLog(revitFilePath));

        // Документ отсоединён и центральной моделью ещё не является: SaveAsCentral создаёт её заново
        // по исходному пути, поэтому суффикс "_отсоединено" в имя файла не попадает.
        document.SaveAs(modelPath, CreateCentralSaveOptions(isWorkshared));

        logger.LogInformation("Resaved: {Path}", PathNormalizer.SanitizeForLog(revitFilePath));

        return ResultFile.Done(revitFilePath);
    }

    private static SaveAsOptions CreateCentralSaveOptions(bool isWorkshared)
    {
        var options = new SaveAsOptions { OverwriteExistingFile = true, Compact = true };

        // SaveAsCentral допустим только для модели с общим доступом; для single-user файла он бросает исключение.
        if (isWorkshared)
        {
            options.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
        }

        return options;
    }
}

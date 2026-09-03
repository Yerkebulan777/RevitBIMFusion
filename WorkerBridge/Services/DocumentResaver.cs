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

        Document document = OpenDetached(application, modelPath, revitFilePath);

        SaveCentral(document, modelPath);

        logger.LogInformation("Resaved: {Path}", PathNormalizer.SanitizeForLog(revitFilePath));

        return ResultFile.Done(revitFilePath);
    }

    private Document OpenDetached(UIApplication application, ModelPath modelPath, string revitFilePath)
    {
        logger.LogInformation("Opening detached with audit: {Path}", PathNormalizer.SanitizeForLog(revitFilePath));

        try
        {
            // OpenDocumentFile вместо OpenAndActivateDocument: пересохранение не обращается к видам,
            // активировать документ в UI не требуется. Вызов синхронный — документ загружен полностью,
            // поэтому ожидание перед SaveAs не нужно.
            Document document = application.Application.OpenDocumentFile(modelPath, RevitFileHelper.CreateAuditDetachOptions());

            string filePath = PathNormalizer.SanitizeForLog(revitFilePath);
            logger.LogInformation("Opened detached (workshared={Workshared}): {Path}", document.IsWorkshared, filePath);

            return document;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Без LogError здесь: единственный LogError пишет WorkerCommandHandler.
            // IOException даёт категорию "Ошибка ввода-вывода", путь подставит ErrorFormatter.
            throw new IOException("Не удалось открыть отсоединённую копию с аудитом", ex);
        }
    }

    private static void SaveCentral(Document document, ModelPath modelPath)
    {
        bool isWorkshared = document.IsWorkshared;

        try
        {
            // Документ отсоединён и центральной моделью ещё не является: SaveAsCentral создаёт её заново
            // по исходному пути, поэтому суффикс "_отсоединено" в имя файла не попадает.
            document.SaveAs(modelPath, CreateCentralSaveOptions(isWorkshared));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new IOException($"Не удалось сохранить центральную модель (workshared={isWorkshared})", ex);
        }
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

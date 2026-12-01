using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

public sealed class DocumentResaver(ILogger<DocumentResaver> logger)
{
    public ResultFile Resave(UIApplication application, string revitFilePath)
    {
        using var dialogMonitor = new RevitDialogMonitor(application, logger, TaskFilePathResolver.TryResolveEnvTaskFile(out _));

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(revitFilePath);

        Document document = OpenDetached(application, modelPath, revitFilePath);

        // Group types and imports go first: their removal frees elements for the purge.
        GroupHelper.CleanupUnusedGroupTypes(document, logger);
        ImportCleanupHelper.DeleteImports(document, logger);
        PurgeHelper.DeleteUnusedElements(document, logger);

        RevitFileHelper.SaveAs(document, modelPath);

        logger.LogInformation("Resaved: {Path}", PathNormalizer.SanitizeForLog(revitFilePath));

        return ResultFile.Done(revitFilePath);
    }

    private Document OpenDetached(UIApplication application, ModelPath modelPath, string revitFilePath)
    {
        logger.LogInformation("Opening detached with audit: {Path}", PathNormalizer.SanitizeForLog(revitFilePath));

        try
        {
            Document document = application.Application.OpenDocumentFile(modelPath, RevitFileHelper.CreateAuditDetachOptions());

            string filePath = PathNormalizer.SanitizeForLog(revitFilePath);
            logger.LogInformation("Opened detached (workshared={Workshared}): {Path}", document.IsWorkshared, filePath);

            return document;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new IOException("Не удалось открыть отсоединённую копию с аудитом", ex);
        }
    }

}

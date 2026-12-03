using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logging;
using FamilyAutoValidator.Core;
using Microsoft.Extensions.Logging;

namespace FamilyAutoValidator.Revit;

/// <summary>Пакетная проверка папки с моделями: отчёт рядом с каждой моделью, строки лога после каждого файла.</summary>
public sealed class FamilyBatchValidator(ILogger<FamilyValidationService> logger)
{
    public List<FmModelValidationResult> ValidateFolder(UIApplication application, FmBatchOptions options)
    {
        var service = new FamilyValidationService(logger);
        List<string> files = [.. Directory.EnumerateFiles(options.Folder, "*.rvt", SearchOption.AllDirectories)];
        var results = new List<FmModelValidationResult>();
        for (int index = 0; index < files.Count; index++)
        {
            string file = files[index];
            options.Progress(file, index, files.Count);
            results.Add(ValidateOne(application, service, options, file));
        }

        return results;
    }

    private FmModelValidationResult ValidateOne(UIApplication application, FamilyValidationService service, FmBatchOptions options, string file)
    {
        var stopwatch = Stopwatch.StartNew();
        string startTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        Document? doc = null;
        bool openedHere = false;
        try
        {
            Document? open = FindOpen(application, file);
            doc = open ?? application.Application.OpenDocumentFile(file);
            openedHere = open is null;
            if (!ProjectCodeResolver.TryParseCode(doc.Title, out int code))
            {
                throw new FamilyValidationException($"Не удалось определить шифр проекта из имени модели «{doc.Title}».");
            }

            FmValidationRun run = service.Validate(doc, options.PackageNumber, FmReportPaths.ModelReport(doc.PathName, doc.Title));
            WriteLog(options.LogPath, file, startTime, stopwatch.Elapsed, $"Готово; процент {run.Summary.Percent}");
            return new FmModelValidationResult(file, code, run.Summary, null, stopwatch.Elapsed);
        }
        catch (FamilyValidationException ex)
        {
            logger.LogWarning("Validation failed for {File}: {Message}", file, ex.Message);
            WriteLog(options.LogPath, file, startTime, stopwatch.Elapsed, ex.Message);
            return new FmModelValidationResult(file, null, null, ex.Message, stopwatch.Elapsed);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Validation failed for {File}", file);
            WriteLog(options.LogPath, file, startTime, stopwatch.Elapsed, ex.Message);
            return new FmModelValidationResult(file, null, null, ex.Message, stopwatch.Elapsed);
        }
        finally
        {
            if (openedHere)
            {
                doc?.Close(false);
            }
        }
    }

    private static Document? FindOpen(UIApplication application, string file)
    {
        return application.Application.Documents.OfType<Document>()
            .FirstOrDefault(doc => string.Equals(doc.PathName, file, StringComparison.OrdinalIgnoreCase));
    }

    private static void WriteLog(string logPath, string file, string startTime, TimeSpan elapsed, string status)
    {
        File.AppendAllText(logPath, $"{startTime}\t{elapsed.TotalSeconds:F1} c\t{Path.GetFileName(file)}\t{status}{Environment.NewLine}");
    }
}

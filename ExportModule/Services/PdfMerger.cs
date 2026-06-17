using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Services;

/// <summary>
/// Слияние PDF-файлов с добавлением закладок.
/// </summary>
public sealed class PdfMerger(ILogger<PdfMerger> logger)
{
    /// <summary>
    /// Объединяет временные PDF в один файл.
    /// </summary>
    /// <param name="items">Пары (модель листа, путь к файлу).</param>
    /// <param name="outputPath">Путь к итоговому файлу.</param>
    /// <param name="addBookmarks">Добавлять ли закладки.</param>
    /// <returns>True, если успешно.</returns>
    public bool Combine(IReadOnlyList<(SheetModel Sheet, string TempFilePath)>? items, string outputPath,  bool addBookmarks)
    {
        if (items is not null && items.Count != 0)
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            try
            {
                using FileStream stream = new(outputPath, FileMode.Create);
                using Document document = new();
                using PdfCopy copy = new(document, stream);
                document.Open();

                int totalPages = 0;

                foreach ((SheetModel sheet, string tempPath) in items)
                {
                    if (!File.Exists(tempPath))
                    {
                        logger.LogWarning("Temp PDF not found, skipping: {Path}", tempPath);
                        continue;
                    }

                    using PdfReader reader = new(tempPath);
                    int pageCount = reader.NumberOfPages;

                    for (int pageNum = 1; pageNum <= pageCount; pageNum++)
                    {
                        try
                        {
                            PdfImportedPage page = copy.GetImportedPage(reader, pageNum);
                            int absolutePage = ++totalPages;
                            copy.AddPage(page);

                            if (addBookmarks && pageNum == 1)
                            {
                                // Закладка на первую страницу листа.
                                string title = string.IsNullOrEmpty(sheet.SheetNumber)
                                    ? sheet.SheetName
                                    : $"{sheet.SheetNumber} — {sheet.SheetName}";
                                _ = new PdfOutline(
                                    copy.RootOutline,
                                    PdfAction.GotoLocalPage(absolutePage, new PdfDestination(PdfDestination.FIT), copy),
                                    title);
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.LogError(ex, "Failed to add page {Page} from {Path}", pageNum, tempPath);
                        }
                    }
                }

                logger.LogInformation("Merged {Sheets} sheets → {Pages} pages → {Output}", items.Count, totalPages, Path.GetFileName(outputPath));

                if (totalPages == 0)
                {
                    logger.LogError("Merge produced 0 pages; deleting output file");
                    if (File.Exists(outputPath))
                    {
                        File.Delete(outputPath);
                    }

                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PDF merge failed: {Message}", ex.Message);
                return false;
            }
        }

        // Ошибка: пустой список файлов.
        logger.LogWarning("PdfMerger.Combine called with empty items list");
        return false;
    }
}

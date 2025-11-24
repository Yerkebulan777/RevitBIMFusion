using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure;

namespace ExportModule.Commands
{
    /// <summary>
    /// Команда для универсального экспорта через ExportModule
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class ExportModuleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    message = "Нет активного документа";
                    return Result.Failed;
                }

                Document doc = uidoc.Document;

                // Проверяем, сохранен ли документ
                if (doc.IsModified && string.IsNullOrEmpty(doc.PathName))
                {
                    _ = TaskDialog.Show("Предупреждение",
                        "Документ не сохранен. Пожалуйста, сохраните документ перед экспортом.");
                    return Result.Cancelled;
                }

                ILogger<ExportModuleCommand> logger;
                try
                {
                    // Пытаемся получить из DI
                    logger = ServiceProviderHost.GetRequiredService<ILogger<ExportModuleCommand>>();
                }
                catch
                {
                    // Fallback если DI не запущен
                    using ILoggerFactory factory = LoggerFactory.Create(b => b.AddDebug().AddConsole());
                    logger = factory.CreateLogger<ExportModuleCommand>();
                }

                ExportCoordinator exportCoordinator = new(logger as ILogger<ExportCoordinator> ?? ServiceProviderHost.GetService<ILogger<ExportCoordinator>>() ?? logger is ILogger<ExportCoordinator> l ? l : new LoggerFactory().CreateLogger<ExportCoordinator>());

                ExportRequest request = ExportRequest.FromDocument(doc);

                // Показываем диалог выбора форматов экспорта
                ExportConfiguration exportConfig = ShowExportDialog();
                if (exportConfig == null)
                {
                    return Result.Cancelled;
                }

                // Выполняем экспорт в выбранные форматы
                List<ExportResult> results = [];

                if (exportConfig.ExportPdf)
                {
                    results.Add(exportCoordinator.Export(uidoc, ExportType.Pdf, request));
                }

                if (exportConfig.ExportDwg)
                {
                    results.Add(exportCoordinator.Export(uidoc, ExportType.Dwg, request));
                }

                if (exportConfig.ExportNwc)
                {
                    results.Add(exportCoordinator.Export(uidoc, ExportType.Nwc, request));
                }

                // Анализируем результаты
                int successCount = results.Count(r => r.IsSuccess);
                int failureCount = results.Count(r => !r.IsSuccess);

                string resultMessage = $"Экспорт завершен:\n" +
                                     $"Успешно: {successCount}\n" +
                                     $"Ошибок: {failureCount}";

                if (failureCount > 0)
                {
                    resultMessage += "\n\nОшибки:\n";
                    IEnumerable<ExportResult> failures = results.Where(r => !r.IsSuccess);
                    foreach (ExportResult failure in failures)
                    {
                        resultMessage += $"- {failure.Message}\n";
                    }
                }

                _ = TaskDialog.Show("Результат экспорта", resultMessage);

                // Открываем папку с результатами, если есть успешные экспорты
                if (successCount > 0 && request.OpenFolderAfterExport)
                {
                    ExportResult successfulResult = results.FirstOrDefault(r => r.IsSuccess);
                    if (successfulResult != null)
                    {
                        string targetDirectory = Path.GetDirectoryName(successfulResult.OutputPath);
                        if (!string.IsNullOrEmpty(targetDirectory) && Directory.Exists(targetDirectory))
                        {
                            ExplorerWindowService.OpenFolder(targetDirectory);
                        }
                    }
                }

                return successCount > 0 ? Result.Succeeded : Result.Failed;
            }
            catch (Exception ex)
            {
                string errorDetails = $"Ошибка экспорта: {ex.Message}\n\nПодробности:\n{ex}";
                StringHelper.CopyToClipboard(errorDetails);

                _ = TaskDialog.Show("Ошибка",
                    $"Произошла ошибка при экспорте:\n{ex.Message}\n\n" +
                    "Подробности скопированы в буфер обмена.");

                message = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// Показывает диалог выбора форматов экспорта
        /// </summary>
        private static ExportConfiguration ShowExportDialog()
        {
            // Простой TaskDialog для выбора форматов
            TaskDialog dialog = new("Выбор форматов экспорта")
            {
                MainInstruction = "Выберите форматы для экспорта:",
                MainContent = "Какие форматы вы хотите экспортировать?",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.Ok
            };

            // В реальном приложении здесь был бы полноценный WPF диалог
            // Пока возвращаем конфигурацию по умолчанию
            TaskDialogResult result = dialog.Show();

            if (result == TaskDialogResult.Ok)
            {
                return new ExportConfiguration
                {
                    ExportPdf = true,
                    ExportDwg = true,
                    ExportNwc = true,
                    StopOnFirstError = false
                };
            }

            return null; // Пользователь отменил
        }
    }
}
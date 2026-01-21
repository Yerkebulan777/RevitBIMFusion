using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ResaveGuard.Documentation
{
    [Transaction(TransactionMode.Manual)]
    public class MinimalMigrationExample : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // ═══════════════════════════════════════════════════════════════════════════
            // БЫЛО (оригинальная версия):
            // ═══════════════════════════════════════════════════════════════════════════
            // var manager = new RevitFileLinkManager(doc);
            // string result = manager.ProcessLinksAndSave(doc.PathName);

            // ═══════════════════════════════════════════════════════════════════════════
            // СТАЛО (оптимизированная версия):
            // ═══════════════════════════════════════════════════════════════════════════
            OptimizedRevitFileLinkManager manager = new(doc);
            string result = manager.ProcessLinksAndSave(doc.PathName);

            // ВСЁ! Больше никаких изменений не нужно.
            // Автоматически получаете:
            //   ✅ Кэширование поиска
            //   ✅ Ранний выход при отличном совпадении
            //   ✅ Защиту от длинных строк
            //   ✅ Проверку блокировки файлов
            //   ✅ Корректное определение дубликатов

            _ = TaskDialog.Show("Success", result);
            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Продвинутый пример с детальным логированием
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AdvancedMigrationExample : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Создаем callback для вывода в TaskDialog
            string log = "";

            void outputCallback(string msg)
            {
                log += msg + "\n";
                System.Diagnostics.Debug.WriteLine(msg);
            }

            // Создаем оптимизированный менеджер с логированием
            OptimizedRevitFileLinkManager manager = new(doc, outputCallback);

            // Запускаем обработку
            string result = manager.ProcessLinksAndSave(doc.PathName);

            // Формируем детальный отчет
            string report = $@"РЕЗУЛЬТАТ ОБРАБОТКИ {new string('=', 80)}

                Статус: {result} Лог обработки: {log} {new string('=', 80)}";

            _ = TaskDialog.Show("Детальный отчет", report);

            return Result.Succeeded;
        }
    }
}


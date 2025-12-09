using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ResaveGuard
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

            // ═══════════════════════════════════════════════════════════════════════════
            // НОВАЯ ВОЗМОЖНОСТЬ: Получаем статистику производительности
            // ═══════════════════════════════════════════════════════════════════════════
            OptimizedRevitFileLinkManager.ProcessingStatistics stats = manager.Statistics;

            // Формируем детальный отчет
            string report = $@"
                РЕЗУЛЬТАТ ОБРАБОТКИ
                {new string('=', 80)}

                Связи в документе:
                  • Всего: {stats.TotalLinks}
                  • Загружено успешно: {stats.LoadedLinks}
                  • Выгружено дубликатов: {stats.UnloadedDuplicates}
                  • Не удалось загрузить: {stats.FailedLoads}

                Производительность:
                  • Время поиска файлов: {stats.SearchTime.TotalSeconds:F2} сек
                  • Время загрузки связей: {stats.LoadingTime.TotalSeconds:F2} сек
                  • Время сохранения: {stats.SavingTime.TotalSeconds:F2} сек

                Эффективность кэша:
                  • Попаданий: {stats.CacheHits}
                  • Промахов: {stats.CacheMisses}
                  • Эффективность: {(stats.CacheHits + stats.CacheMisses > 0 ?
                      (double)stats.CacheHits / (stats.CacheHits + stats.CacheMisses) * 100 : 0):F1}%

                {new string('=', 80)}
                Статус: {result}
                ";

            _ = TaskDialog.Show("Детальный отчет", report);

            return Result.Succeeded;
        }
    }

    
}

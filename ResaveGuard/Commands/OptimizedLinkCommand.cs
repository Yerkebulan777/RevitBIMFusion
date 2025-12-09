using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ResaveGuard.Services;

namespace ResaveGuard.Commands
{
    /// <summary>
    /// Пример использования оптимизированного менеджера связей
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class OptimizedLinkCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Создаем менеджер
            OptimizedRevitFileLinkManager manager = new(doc);

            // Обрабатываем связи и сохраняем
            string result = manager.ProcessLinksAndSave(doc.PathName);

            // Показываем результат
            _ = TaskDialog.Show("Result", result);

            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Пример использования с логированием в TaskDialog
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class OptimizedLinkCommandWithLog : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Накапливаем логи
            string log = "";
            void LogCallback(string msg)
            {
                log += msg + "\n";
                System.Diagnostics.Debug.WriteLine(msg);
            }

            // Создаем менеджер с логированием
            OptimizedRevitFileLinkManager manager = new(doc, LogCallback);

            // Обрабатываем связи и сохраняем
            string result = manager.ProcessLinksAndSave(doc.PathName);

            // Показываем полный лог
            _ = TaskDialog.Show("Processing Log", log + "\n\nResult: " + result);

            return Result.Succeeded;
        }
    }
}

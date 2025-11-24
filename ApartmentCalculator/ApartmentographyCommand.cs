using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class ApartmentographyCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                Document doc = uidoc.Document;

                // Создаем логгер
                IModuleLogger logger = LoggerFactory.CreateLogger<ApartmentographyCommand>(doc.PathName);
                
                logger.Information("Запуск команды квартирографии");

                // Создаем анализатор с логгером
                BuildingAnalyzer analyzer = new(logger);

                using (Transaction t = new(doc, "Квартирография"))
                {
                    t.Start();
                    
                    // Запуск анализа
                    var results = analyzer.Analyze(doc);
                    
                    logger.Information("Анализ завершен. Найдено помещений: {Count}", results.Count);
                    
                    t.Commit();
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class ApartmentographyCommand(ILogger<ApartmentographyCommand> logger) : IExternalCommand
    {
        private readonly ILogger<ApartmentographyCommand> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                Document doc = uidoc.Document;

                _logger.LogInformation("Запуск команды квартирографии");

                // Создаем анализатор с логгером из DI
                BuildingAnalyzer analyzer = new(_logger);

                using (Transaction t = new(doc, "Квартирография"))
                {
                    t.Start();
                    
                    // Запуск анализа
                    var results = analyzer.Analyze(doc);
                    
                    _logger.LogInformation("Анализ завершен. Найдено помещений: {Count}", results.Count);
                    
                    t.Commit();
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка выполнения команды квартирографии");
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}

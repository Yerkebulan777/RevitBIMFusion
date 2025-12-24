using ApartmentCalculator.Model;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class ApartographyCommand : IExternalCommand
    {
        private readonly ILogger<ApartographyCommand> _logger;

        public ApartographyCommand()
        {
            _logger = Host.GetService<ILogger<ApartographyCommand>>()
                ?? throw new InvalidOperationException("ILogger<ApartographyCommand> не зарегистрирован");
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uidoc = commandData.Application.ActiveUIDocument;

                _logger.LogInformation("Запуск команды квартирографии");

                Document doc = uidoc.Document;

                BuildingAnalyzer analyzer = new(_logger);

                using Transaction trx = new(doc, "Квартирография");

                trx.Start();

                List<RoomInfo> results = analyzer.Analyze(doc);

                _logger.LogInformation("Найдено помещений: {HasItems}", results.Count);

                trx.Commit();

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

    public static class ServiceExtensions
    {
        public static T GetService<T>() where T : class
        {
            return _host!.Services.GetRequiredService<T>();
        }
    }
}

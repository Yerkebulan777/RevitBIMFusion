using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions.UI;
using RevitBIMFusion.Commands.Dispatched;

namespace RevitBIMFusion.Infrastructure.Ui;

internal static class RibbonPanelBuilder
{
    public static void Create(UIControlledApplication application)
    {
        if (application is null)
        {
            throw new ArgumentNullException(nameof(application));
        }

        RibbonPanel panel = application.CreatePanel("Commands", "RevitBIMFusion");
        string assemblyLocation = typeof(RibbonPanelBuilder).Assembly.Location;

        // ponytail: одна кнопка — экспорт идёт только через WorkerBridge.
        // Ручная отладка: выбрать task XML и имитировать Worker-запуск.
        // Worker доступен всегда, даже без открытого документа — он сам открывает
        // RVT-файл по task.FilePath. AvailabilityClassName отключает стандартное
        // поведение Revit (кнопка неактивна без документа).
        var buttonData = new PushButtonData("Worker", " Worker ", assemblyLocation, typeof(WorkerCommand).FullName)
        {
            AvailabilityClassName = typeof(WorkerAvailability).FullName,
            ToolTip = "Run a BIM command by the Worker contract (TaskFile/ResultFile XML). Production: launched by Worker with a task-file CLI arg. Manual debug: pick a task XML to simulate a Worker invocation."
        };

        panel.AddItem(buttonData);
    }
}

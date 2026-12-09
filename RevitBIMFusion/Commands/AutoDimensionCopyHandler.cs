using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

/// <summary>
/// AUTODIM → Copy to Floors: выбор целевых планов, preflight и создание новых размеров.
/// Отдельная ветка: обычный Run и его настройки не вызываются.
/// </summary>
public sealed class AutoDimensionCopyHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        message = string.Empty;
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        if (uidoc is null)
        {
            message = "Откройте проект Revit.";
            return Result.Failed;
        }

        if (!DimensionCopyCoordinator.TryGetSource(uidoc.ActiveView, out ViewPlan source, out message))
        {
            return Result.Failed;
        }

        List<DimensionCopyTargetRow> targets = DimensionCopyCoordinator.CollectTargets(source);
        if (targets.Count == 0)
        {
            message = "Нет подходящих видов. Нужны основные архитектурные планы других этажей с ориентацией «Условный север».";
            return Result.Failed;
        }

        var window = new DimensionCopyWindow(source.Name, targets);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        IReadOnlyList<long> selected = window.ShowDialog() == true ? window.SelectedIds : [];
        bool detailedLog = window.DetailedLog;
        if (selected.Count == 0)
        {
            return Result.Cancelled;
        }

        // Вид мог быть изменён/закрыт за время работы модального окна — проверяем заново.
        if (uidoc.Document.GetElement(source.Id) is not ViewPlan current || !current.IsValidObject)
        {
            message = "Исходный вид больше недоступен.";
            return Result.Failed;
        }

        LogManager.Initialize(uidoc.Document.Title, "DIM");
        if (detailedLog)
        {
            // Initialize сбрасывает уровень на Information, Shutdown сбросит обратно.
            LogManager.MinimumLevel = Microsoft.Extensions.Logging.LogLevel.Debug;
        }

        try
        {
            DimensionCopyPlan plan = DimensionCopyCoordinator.BuildPlan(current, selected);
            if (plan.TargetCount == 0)
            {
                message = "Выбранные виды больше не подходят для копирования.";
                return Result.Failed;
            }

            // Apply рисует маркеры пропусков и там, где создавать нечего. Результат всегда Succeeded:
            // Failed/Cancelled откатил бы и маркеры, а итог уже показан в окне (второй диалог Revit не нужен).
            DimensionCopyResult result = DimensionCopyCoordinator.Apply(plan);
            ShowReport(commandData, plan.CreatableCount == 0 ? [.. result.Lines, "Нечего создавать."] : result.Lines);
            return Result.Succeeded;
        }
        finally
        {
            LogManager.Shutdown();
        }
    }

    private static void ShowReport(ExternalCommandData commandData, IEnumerable<string> lines)
    {
        var window = new DimensionCopyResultWindow("Результат копирования размеров", lines);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        _ = window.ShowDialog();
    }
}

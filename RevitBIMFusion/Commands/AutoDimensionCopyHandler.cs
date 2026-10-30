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
            message = "ActiveUIDocument: null.";
            return Result.Failed;
        }

        if (!DimensionCopyCoordinator.TryGetSource(uidoc.ActiveView, out ViewPlan source, out message))
        {
            return Result.Failed;
        }

        List<DimensionCopyTargetRow> targets = DimensionCopyCoordinator.CollectTargets(source);
        if (targets.Count == 0)
        {
            message = "Нет подходящих целевых планов: нужны основные архитектурные планы других уровней в Project North.";
            return Result.Failed;
        }

        var window = new DimensionCopyWindow(source.Name, targets);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        IReadOnlyList<long> selected = window.ShowDialog() == true ? window.SelectedIds : [];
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
        try
        {
            DimensionCopyPlan plan = DimensionCopyCoordinator.BuildPlan(current, selected);
            if (plan.TargetCount == 0)
            {
                message = "Выбранные виды больше не подходят для копирования.";
                return Result.Failed;
            }

            if (plan.CreatableCount == 0)
            {
                ShowReport(commandData, plan.PreviewLines, "Нечего создавать: все размеры пропущены или уже есть.");
                return Result.Cancelled;
            }

            DimensionCopyResult result = DimensionCopyCoordinator.Apply(plan);
            ShowReport(commandData, result.Lines, null);
            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            // Полный текст уже в окне результата: иначе Revit покажет второй диалог с тем же содержимым.
            message = $"Copy to Floors: создано {result.Created}, пропущено {result.Skipped}, ошибок {result.Failed}. Подробности — в логе DIM.";
            return Result.Failed;
        }
        finally
        {
            LogManager.Shutdown();
        }
    }

    private static void ShowReport(ExternalCommandData commandData, IEnumerable<ReportLine> lines, string? footer)
    {
        var window = new DimensionCopyResultWindow("AUTODIM — копирование размеров", lines, footer);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        _ = window.ShowDialog();
    }
}

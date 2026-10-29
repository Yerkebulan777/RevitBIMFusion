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
/// AUTODIM → Copy to Floors: выбор целевых планов, preflight, подтверждение и создание новых размеров.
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
                TaskDialog.Show("AUTODIM — копирование размеров", plan.Preview + Environment.NewLine + Environment.NewLine + "Нечего создавать: все цепочки пропущены или уже есть.");
                return Result.Cancelled;
            }

            if (!Confirm(plan))
            {
                return Result.Cancelled;
            }

            DimensionCopyResult result = DimensionCopyCoordinator.Apply(plan);
            TaskDialog.Show("AUTODIM — копирование размеров", result.Message);
            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            // Полный текст уже в TaskDialog: иначе Revit покажет второй диалог с тем же содержимым.
            message = $"Copy to Floors: создано {result.Created}, пропущено {result.Skipped}, ошибок {result.Failed}. Подробности — в логе DIM.";
            return Result.Failed;
        }
        finally
        {
            LogManager.Shutdown();
        }
    }

    private static bool Confirm(DimensionCopyPlan plan)
    {
        var dialog = new TaskDialog("AUTODIM — копирование размеров")
        {
            MainInstruction = $"Создать размеры на {plan.TargetCount} видах?",
            MainContent = plan.Preview + Environment.NewLine + Environment.NewLine
                + "Существующие размеры не удаляются и не изменяются. Повторный запуск не создаёт дубликаты.",
            CommonButtons = TaskDialogCommonButtons.None,
            AllowCancellation = true,
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Применить", $"Готово к созданию: {plan.CreatableCount}");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Отмена");
        return dialog.Show() == TaskDialogResult.CommandLink1;
    }
}

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

/// <summary>Полный прогон авторазмеров на активном Floor Plan. Типы H/V читаются из AutoDimension.xml.</summary>
public sealed class AutoDimensionHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "ActiveUIDocument: null.";
            return Result.Failed;
        }

        View? view = uidoc.ActiveView;

        if (view is ViewPlan viewPlan)
        {
            if (viewPlan.GenLevel == null)
            {
                message = "Level: null.";
                return Result.Failed;
            }

            if (viewPlan.ViewType != ViewType.FloorPlan)
            {
                message = $"ActiveView: {viewPlan.ViewType}.";
                return Result.Failed;
            }

            if (viewPlan.Discipline != ViewDiscipline.Architectural)
            {
                message = $"Discipline: {viewPlan.Discipline}.";
                return Result.Failed;
            }

            Parameter orientationParam = viewPlan.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);

            if (!orientationParam.HasValue || orientationParam.AsInteger() != 0)
            {
                message = "Orientation: Требуется Project North.";
                return Result.Failed;
            }

            message = "Floor Plan Discipline: Architectural, Orientation: Project North.";

            LogManager.Initialize(uidoc.Document.Title, "DIM");
            DimensionResult result = PlanDimensionCoordinator.Execute(viewPlan);

            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            message = result.Message;
            return Result.Failed;
        }

        message = $"ActiveView: {view?.ViewType}";
        return Result.Failed;
    }
}

/// <summary>
/// Окно настроек AUTODIM: шаги, пороги и типы H/V. «Применить»: изменён алгоритм — Run заново
/// (он сам снимает прошлые линии и размеры); изменены только видимость или типы — без прогона,
/// видимость выставляется на активном виде.
/// </summary>
public sealed class AutoDimensionSettingsHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        var window = new DimensionSettingsWindow(uidoc?.Document);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        bool saved = window.ShowDialog() == true;
        message = string.Empty;
        if (!saved)
        {
            return Result.Cancelled;
        }

        if (window.AlgorithmChanged)
        {
            return new AutoDimensionHandler().Execute(commandData, out message);
        }

        if (uidoc?.ActiveView is View view)
        {
            return DimStyleToggle.ApplySavedVisibility(uidoc.Document, view, out message);
        }

        return Result.Succeeded;
    }
}

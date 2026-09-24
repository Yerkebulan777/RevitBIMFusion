using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

/// <summary>Полный прогон авторазмеров на активном Floor Plan. useSavedTypes — без диалога H/V (повтор из Settings).</summary>
public sealed class AutoDimensionHandler(bool useSavedTypes = false) : IApplicationCommandHandler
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
            DimensionResult result = PlanDimensionCoordinator.Execute(uidoc, viewPlan, useSavedTypes);

            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            if (result.IsCancelled)
            {
                message = "Отменено пользователем.";
                return Result.Cancelled;
            }

            message = result.Message;
            return Result.Failed;
        }

        message = $"ActiveView: {view?.ViewType}";
        return Result.Failed;
    }
}

/// <summary>
/// Окно настроек алгоритма AUTODIM. «Применить»: изменён алгоритм — Run заново с сохранёнными типами H/V
/// (он сам снимает прошлые линии и размеры); изменена только видимость — выставить её на активном виде.
/// </summary>
public sealed class AutoDimensionSettingsHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        var window = new DimensionSettingsWindow();
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        bool saved = window.ShowDialog() == true;
        message = string.Empty;
        if (!saved)
        {
            return Result.Cancelled;
        }

        if (window.AlgorithmChanged)
        {
            return new AutoDimensionHandler(useSavedTypes: true).Execute(commandData, out message);
        }

        if (uidoc?.ActiveView is View view)
        {
            return DimStyleToggle.ApplySavedVisibility(uidoc.Document, view, out message);
        }

        return Result.Succeeded;
    }
}

public class DimStyleVisibilityHandler : IApplicationCommandHandler
{
    private readonly Apply _apply;

    protected delegate Result Apply(Document doc, View view, out string message);

    public DimStyleVisibilityHandler(Func<Document, Category?> category)
        : this((Document doc, View view, out string message) => DimStyleToggle.Flip(doc, view, category, out message))
    {
    }

    protected DimStyleVisibilityHandler(string styleName)
        : this(doc => DimStyleToggle.LineStyle(doc, styleName))
    {
    }

    protected DimStyleVisibilityHandler(Apply apply) => _apply = apply;

    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        if (uidoc?.ActiveView is not View view)
        {
            message = "ActiveView: null.";
            return Result.Failed;
        }

        return _apply(uidoc.Document, view, out message);
    }
}

public sealed class DimContourVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Contour);

public sealed class DimPerimVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Perim);

public sealed class DimFinishVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Finish);

public sealed class DimGapVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Gap);

public sealed class DimRoomMergeVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.RoomMerge);

public sealed class DimOffsetVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Offset);

public sealed class DimExtendVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Extend);

public sealed class DimCrossMergeVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.CrossMerge);

public sealed class DimWeightVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Weight);

public sealed class DimHolesVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Holes);

public sealed class DimSharedVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Shared);

public sealed class DimNestedVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Nested);

public sealed class DimExtraVisibilityHandler() : DimStyleVisibilityHandler(DimLineStyles.Extra);

public sealed class DimDimensionsVisibilityHandler() : DimStyleVisibilityHandler(DimStyleToggle.FlipDimensions);

public sealed class DimOnlyDimensionsHandler() : DimStyleVisibilityHandler(DimStyleToggle.FlipRooms);

internal static class DimVisibilityHandlers
{
    private static readonly Dictionary<Type, Func<IApplicationCommandHandler>> _map = new()
    {
        [typeof(DimContourVisibilityHandler)] = static () => new DimContourVisibilityHandler(),
        [typeof(DimPerimVisibilityHandler)] = static () => new DimPerimVisibilityHandler(),
        [typeof(DimFinishVisibilityHandler)] = static () => new DimFinishVisibilityHandler(),
        [typeof(DimGapVisibilityHandler)] = static () => new DimGapVisibilityHandler(),
        [typeof(DimRoomMergeVisibilityHandler)] = static () => new DimRoomMergeVisibilityHandler(),
        [typeof(DimOffsetVisibilityHandler)] = static () => new DimOffsetVisibilityHandler(),
        [typeof(DimExtendVisibilityHandler)] = static () => new DimExtendVisibilityHandler(),
        [typeof(DimCrossMergeVisibilityHandler)] = static () => new DimCrossMergeVisibilityHandler(),
        [typeof(DimWeightVisibilityHandler)] = static () => new DimWeightVisibilityHandler(),
        [typeof(DimHolesVisibilityHandler)] = static () => new DimHolesVisibilityHandler(),
        [typeof(DimSharedVisibilityHandler)] = static () => new DimSharedVisibilityHandler(),
        [typeof(DimNestedVisibilityHandler)] = static () => new DimNestedVisibilityHandler(),
        [typeof(DimExtraVisibilityHandler)] = static () => new DimExtraVisibilityHandler(),
        [typeof(DimDimensionsVisibilityHandler)] = static () => new DimDimensionsVisibilityHandler(),
        [typeof(DimOnlyDimensionsHandler)] = static () => new DimOnlyDimensionsHandler(),
    };

    public static bool TryResolve(Type type, out IApplicationCommandHandler handler)
    {
        if (_map.TryGetValue(type, out Func<IApplicationCommandHandler>? create))
        {
            handler = create();
            return true;
        }

        handler = null!;
        return false;
    }
}

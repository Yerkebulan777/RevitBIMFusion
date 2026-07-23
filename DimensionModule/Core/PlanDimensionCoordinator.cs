using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        PrepareCategoryVisibility(doc, view, logger);

        FilteredElementCollector collectedElements = PlanViewElementCollector.Collect(doc, view);

        PrepareElementVisibility(doc, view, collectedElements, logger);

        // Шаг 1: concave hull по углам наружных граней (+ room separation); элементы скрытые на виде включены.
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collectedElements, logger);
        XYZ buildingCentroid = PerimeterElementFinder.ComputeBuildingCentroid(collectedElements);

        if (perimeter.Count <= 3)
        {
            string reason = $"Недостаточно периметральных элементов для простановки размеров (найдено {perimeter.Count}).";
            logger.LogWarning(reason);
            return DimensionResult.Failure(reason);
        }

        // Шаг 2: разбить периметр на колинеарные группы — каждая группа = одна размерная цепочка.
        List<(XYZ Direction, List<Element> Elements)> clusters = WallCollinearClusterer.Cluster(perimeter, logger);

        int chainsCreated = 0;
        List<Element> allDimmed = new(100);
        string? lastError = null;

        try
        {
            if (!TransactionHelper.CreateTransaction(doc, "Debug dimension lines", () =>
                {
                    foreach ((XYZ direction, List<Element> elements) in clusters)
                    {
                        if (elements.Count < 2)
                        {
                            logger.LogDebug("Cluster [{X:F2},{Y:F2}]: {Count} element(s) < 2 — skipped", direction.X, direction.Y, elements.Count);
                            continue;
                        }

                        // Временно: рисуем отладочную линию вместо цепочки размеров.
                        if (DimensionService.TryDrawDebugChainLine(doc, view, elements, direction, buildingCentroid, logger, out string? chainError))
                        {
                            allDimmed.AddRange(elements);
                            chainsCreated++;
                        }
                        else if (!string.IsNullOrWhiteSpace(chainError))
                        {
                            lastError = chainError;
                            logger.LogWarning(
                                "Cluster [{X:F2},{Y:F2}]: {Error}",
                                direction.X,
                                direction.Y,
                                chainError);
                        }
                    }
                }, logger))
            {
                string reason = lastError ?? "Транзакция создания размеров не выполнена.";
                logger.LogError("Auto-dimension transaction failed for view {ViewName}: {Reason}", view.Name, reason);
                return DimensionResult.Failure(reason);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            return DimensionResult.Failure(ex.Message);
        }

        if (chainsCreated > 0)
        {
            var uidoc = new UIDocument(doc);
            uidoc.Selection.SetElementIds([.. allDimmed.Select(e => e.Id)]);
            logger.LogInformation("Auto-dimension done: {Chains} chains, {Elements} elements dimmed", chainsCreated, allDimmed.Count);
            return DimensionResult.Success();
        }

        string failure = lastError ?? "Не удалось создать ни одной размерной цепочки.";
        logger.LogWarning("Auto-dimension produced no chains for view {ViewName}: {Reason}", view.Name, failure);
        return DimensionResult.Failure(failure);
    }

    // Шаблон вида может переопределять видимость вертикальных конструкций — снимаем его и включаем
    // видимость необходимых категорий, чтобы коллектор мог собрать все нужные элементы.
    private static void PrepareCategoryVisibility(Document doc, ViewPlan view, ILogger logger)
    {
        _ = TransactionHelper.CreateTransaction(doc, "Prepare category visibility for auto-dimension", () =>
        {
            if (view.ViewTemplateId != ElementId.InvalidElementId)
            {
                view.ViewTemplateId = ElementId.InvalidElementId;
                logger.LogDebug("View template removed from view {ViewName}", view.Name);
            }

            foreach (BuiltInCategory category in PlanViewElementCollector._categories)
            {
                var categoryId = category.ToElementId();

                if (view.CanCategoryBeHidden(categoryId) && view.GetCategoryHidden(categoryId))
                {
                    view.SetCategoryHidden(categoryId, false);
                }
            }
        }, logger);
    }

    // Показываем скрытые элементы на виде: стены, несущие колонны и room separation,
    // иначе размерная цепочка не сможет на них сослаться.
    private static void PrepareElementVisibility(Document doc, ViewPlan view, IEnumerable<Element> collectedElements, ILogger logger)
    {
        _ = TransactionHelper.CreateTransaction(doc, "Prepare element visibility for auto-dimension", () =>
        {
            var hiddenIds = collectedElements
                .Where(e => e.CanBeHidden(view) && e.IsHidden(view))
                .Select(e => e.Id)
                .ToList();

            if (hiddenIds.Count > 0)
            {
                view.UnhideElements(hiddenIds);
                logger.LogInformation("Unhidden {Count} elements in view {ViewName}", hiddenIds.Count, view.Name);
            }
        }, logger);
    }
}

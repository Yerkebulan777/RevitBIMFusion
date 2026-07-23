using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public bool Execute(ViewPlan view)
    {
        Document doc = view.Document;

        PrepareCategoryVisibility(doc, view, logger);

        FilteredElementCollector collectedElements = PlanViewElementCollector.Collect(doc, view);

        PrepareElementVisibility(doc, view, collectedElements, logger);

        // Шаг 1: concave hull по углам наружных граней (+ room separation); элементы скрытые на виде включены.
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collectedElements, logger);
        XYZ buildingCentroid = PerimeterElementFinder.ComputeBuildingCentroid(collectedElements);

        if (perimeter.Count > 3)
        {
            // Шаг 2: разбить периметр на колинеарные группы — каждая группа = одна размерная цепочка.
            List<(XYZ Direction, List<Element> Elements)> clusters = WallCollinearClusterer.Cluster(perimeter, logger);

            int chainsCreated = 0;
            List<Element> allDimmed = new(100);

            try
            {
                _ = TransactionHelper.CreateTransaction(doc, "Debug dimension lines", () =>
                {
                    foreach ((XYZ direction, List<Element> elements) in clusters)
                    {
                        if (elements.Count < 2)
                        {
                            logger.LogDebug("Cluster [{X:F2},{Y:F2}]: {Count} element(s) < 2 — skipped", direction.X, direction.Y, elements.Count);
                            continue;
                        }

                        // Временно: рисуем отладочную линию вместо цепочки размеров.
                        if (DimensionService.TryDrawDebugChainLine(doc, view, elements, direction, buildingCentroid, logger))
                        {
                            allDimmed.AddRange(elements);
                            chainsCreated++;
                        }
                    }
                }, logger);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
                _ = TaskDialog.Show("AutoDimension", $"Сбой автоматической простановки размеров: {ex.Message}");
                chainsCreated = 0;
            }

            if (chainsCreated > 0)
            {
                var uidoc = new UIDocument(doc);
                uidoc.Selection.SetElementIds([.. allDimmed.Select(e => e.Id)]);
                logger.LogInformation("Auto-dimension done: {Chains} chains, {Elements} elements dimmed", chainsCreated, allDimmed.Count);
                return true;
            }

            return false;
        }

        return false;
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

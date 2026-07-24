using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        FilteredElementCollector collectedElements;
        try
        {
            collectedElements = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return DimensionResult.Failure($"Не удалось подготовить видимость категорий для просмотра {view.Name}", logger, ex);
        }

        _ = PrepareElementVisibility(doc, view, collectedElements, logger);

        // Шаг 1: concave hull по углам наружных граней (+ room separation); элементы скрытые на виде включены.
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collectedElements, logger);
        XYZ buildingCentroid = PerimeterElementFinder.ComputeBuildingCentroid(collectedElements);

        if (perimeter.Count < 3)
        {
            return DimensionResult.Failure($"Недостаточно периметральных элементов для простановки размеров (найдено {perimeter.Count}).", logger);
        }

        // Шаг 2: разбить периметр на колинеарные группы — каждая группа = одна размерная цепочка.
        List<(XYZ Direction, List<Element> Elements)> clusters = WallCollinearClusterer.Cluster(perimeter, logger);

        int chainsCreated = 0;
        string? lastError = null;
        List<Element> allDimmed = new(100);
        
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
                return DimensionResult.Failure($"Auto-dimension transaction failed for view {view.Name}: {reason}", logger, LogLevel.Error);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return DimensionResult.Failure($"Auto-dimension failed for view {view.Name}", logger, ex);
        }

        if (chainsCreated > 0)
        {
            var uidoc = new UIDocument(doc);
            uidoc.Selection.SetElementIds([.. allDimmed.Select(e => e.Id)]);
            return DimensionResult.Success(logger, $"Auto-dimension done: {chainsCreated} chains, {allDimmed.Count} elements dimmed");
        }

        string failure = lastError ?? "Не удалось создать ни одной размерной цепочки.";
        return DimensionResult.Failure($"Auto-dimension produced no chains for view {view.Name}: {failure}", logger);
    }

    // Показываем скрытые элементы на виде: стены, несущие колонны и room separation,
    // иначе размерная цепочка не сможет на них сослаться.
    private static bool PrepareElementVisibility(Document doc, ViewPlan view, IEnumerable<Element> collectedElements, ILogger logger)
    {
        return TransactionHelper.CreateTransaction(doc, "Prepare element visibility for auto-dimension", () =>
        {
            var hiddenIds = collectedElements.Where(elem => elem.CanBeHidden(view) && elem.IsHidden(view)).Select(e => e.Id).ToList();

            if (hiddenIds.Count > 0)
            {
                view.UnhideElements(hiddenIds);
                logger.LogInformation("Unhidden {Count} elements in view {ViewName}", hiddenIds.Count, view.Name);
            }

        }, logger);
    }



}

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger, PlanDimensionOptions? options = null)
{
    private readonly PlanDimensionOptions _options = options ?? PlanDimensionOptions.Default;

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        logger.LogInformation("=== Auto Dimension: {View}, level={Level} ===", view.Name, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);

        logger.LogInformation("Шаг 0: собрано элементов={Count}", collected.Count);

        // Topology нужна только для debug-контура; production-отбор идёт по flood-fill.
        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(
            collected,
            _options.CreatePerimeterDimensions && _options.UseDebugLines,
            logger);
        List<Element> perimeter = perimeterFindResult.Elements;
        GridFloodFill? grid = perimeterFindResult.Grid;

        logger.LogInformation("Шаг 1: периметр={Count}", perimeter.Count);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        List<RoomBoundarySegment> boundaries = [];

        if (_options.CreateRoomDimensions)
        {
            _ = RoomBoundingFilter.Apply(collected, doc, logger);

            List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
            logger.LogInformation("Шаг 2a: помещений={Count}", rooms.Count);

            if (rooms.Count == 0)
            {
                logger.LogWarning("Помещения на уровне не найдены — room-размеры пропущены");
            }

            boundaries = RoomBoundaryCollector.Collect(rooms, logger);
        }

        string txName = BuildTransactionName();

        int perimeterCreated = -1;
        int roomCreated = -1;

        if (!TransactionHelper.CreateTransaction(
                doc,
                txName,
                () =>
                {
                    if (_options.CreatePerimeterDimensions)
                    {
                        if (_options.UseDebugLines)
                        {
                            _ = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, collected, logger);
                        }
                        else
                        {
                            DimensionChainWriteResult perimeterResult = PerimeterDimensionService.CreateChains(
                                doc,
                                view,
                                perimeter,
                                collected,
                                grid,
                                logger);

                            perimeterCreated = perimeterResult.Created;

                            if (perimeterResult.Created == 0 && perimeter.Count > 0)
                            {
                                logger.LogWarning(
                                    "Периметр: 0 цепочек из {PerimeterCount} элементов",
                                    perimeter.Count);
                            }
                        }
                    }

                    if (_options.CreateRoomDimensions)
                    {
                        List<RoomMergedLine> chains = RoomOffsetLineBuilder.Build(boundaries, logger);

                        if (_options.UseDebugLines)
                        {
                            _ = RoomDimensionService.DrawDebugLines(doc, view, chains, logger);
                        }
                        else
                        {
                            if (chains.Count == 0 && boundaries.Count > 0)
                            {
                                logger.LogWarning(
                                    "Offset: 0 цепочек из {BoundaryCount} merge-сегментов",
                                    boundaries.Count);
                            }

                            DimensionChainWriteResult roomResult = RoomDimensionService.CreateChains(doc, view, chains, logger);
                            roomCreated = roomResult.Created;
                        }
                    }
                },
                logger))
        {
            logger.LogWarning("Транзакция «{TxName}» не выполнена", txName);
        }

        logger.LogInformation(
            "=== Auto Dimension итог: периметр={Perimeter}, комнаты={Room} ===",
            perimeterCreated >= 0 ? perimeterCreated.ToString() : "выкл",
            roomCreated >= 0 ? roomCreated.ToString() : "выкл");

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено периметра: {Count}", perimeter.Count);

        GeometryHelper.LogRoomSideNormalSummary(logger);

        return DimensionResult.Success();
    }


    private string BuildTransactionName()
    {
        if (_options.CreatePerimeterDimensions && _options.CreateRoomDimensions)
        {
            return _options.UseDebugLines ? "Debug perimeter + room lines" : "Perimeter + room dimensions";
        }

        if (_options.CreatePerimeterDimensions)
        {
            return _options.UseDebugLines ? "Debug perimeter lines" : "Perimeter dimensions";
        }

        return _options.UseDebugLines ? "Debug room lines" : "Room dimensions";
    }
}

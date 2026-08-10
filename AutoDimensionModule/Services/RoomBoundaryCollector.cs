using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.IFC;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Помещения и finish-границы: сбор → категориальный отсев → offset (шаг 8) → жадный merge
/// сквозь комнаты на офсетнутых линиях (RoomLineMerger) → геометрический отсев (short/sharedSmall).</summary>
public static class RoomBoundaryCollector
{
    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        StoreFreeBoundaryFaces = true,
    };

    private static readonly double _elementMatchTolerance = UnitManager.MmToFoot(DimensionThresholds.ElementMatchToleranceMm);

    /// <summary>Валидные помещения уровня: размещённые, Area &gt; 0, по убыванию площади.</summary>
    public static List<Room> GetRoomsOnLevel(ViewPlan view)
    {
        Document doc = view.Document;
        var rooms = new List<Room>();

        if (view.GenLevel is null)
        {
            return rooms;
        }

        FilteredElementCollector collector = new FilteredElementCollector(doc)
            .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id));

        foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
        {
            if (spatialElement is Room { Location: LocationPoint, Area: > 0 } room)
            {
                rooms.Add(room);
            }
        }

        // Большие первыми: их границы — опорные до фильтра малых.
        rooms.Sort(static (left, right) => right.Area.CompareTo(left.Area));

        return rooms;
    }


    /// <summary>Сбор finish-границ всех помещений → категориальный отсев → offset каждой грани
    /// (своей комнатой) → жадный merge офсетнутых линий сквозь все комнаты → геометрический отсев.</summary>
    public static List<RoomLine> Collect(IEnumerable<Room> rooms, ViewPlan view, ILogger? logger = null)
    {
        var segments = new List<RoomBoundarySegment>(1000);
        int unresolved = 0;

        foreach (Room room in rooms)
        {
            IList<IList<BoundarySegment>>? segmentLoops = room.GetBoundarySegments(_boundaryOptions);

            BoundarySegment[] sourceSegments = [.. segmentLoops.SelectMany(static loop => loop)];

            IList<CurveLoop> curveLoops = ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, _boundaryOptions, cleanCurves: true);

            if (curveLoops.Count > 0)
            {
                RegisterRoomPolygonFromCurveLoops(room, curveLoops);

                foreach (CurveLoop curveLoop in curveLoops)
                {
                    // На петлю, не на комнату: петли независимы (внешний контур + отдельная петля-дыра
                    // у колонны/шахты) — подстановка id через границу петель приписала бы кусок дыры
                    // последней опознанной грани внешнего контура, физически с ней не связанной.
                    ElementId lastResolvedId = ElementId.InvalidElementId;

                    foreach (Curve curve in curveLoop)
                    {
                        ElementId elementId = ResolveElementId(curve, sourceSegments);

                        if (elementId == ElementId.InvalidElementId)
                        {
                            // Контур обходится по порядку, поэтому неопознанный кусок — почти всегда
                            // продолжение предыдущей грани (скос, добор, стык). Без подстановки такая
                            // грань шла мимо категориального отсева и оставалась в индексе shared-стен
                            // как «ничей» элемент.
                            unresolved++;
                            elementId = lastResolvedId;
                        }
                        else
                        {
                            lastResolvedId = elementId;
                        }

                        AddTessellatedSegments(room, elementId, curve, segments);
                    }
                }
            }
        }

        int rawCount = segments.Count;

        var elementCache = new Dictionary<ElementId, Element?>();

        // Порядок: offset → merge → отсев. Отсеивать до merge нельзя — выброшенная грань оставляет в
        // ряду дыру, и если элемент шире моста (FinishBoundaryMergeGapMm), ряд разваливается на куски.
        List<RoomLine> offsetLines = RoomOffsetLineBuilder.Build(segments, logger);

        List<RoomLine> mergedLines = RoomLineMerger.MergeOffsetLines(offsetLines, logger);

        RoomBoundaryFilter.CategoryResult categoryFiltered = RoomBoundaryFilter.ApplyCategoryFilter(mergedLines, view, elementCache, logger);

        RoomBoundaryFilter.GeometricResult filtered = RoomBoundaryFilter.ApplyGeometricFilter(
            categoryFiltered.Lines, categoryFiltered.InsulationElementIds, logger);

        logger?.LogInformation(
            "room-границы: сегменты {RawCount}→линий {Merged}→{CategoryKept}→{Final}; " +
            "отсев граней: раздел {Separation}, колонн {Column}, витраж {Curtain}, скрыт {Hidden}, тонк {Thin}, врем {Temporary}; " +
            "отсев линий: пустых {Dropped}, short {Short}, shared {SharedSmall}; утеплит {Insulation}; без id {Unresolved}",
            rawCount,
            mergedLines.Count,
            categoryFiltered.Lines.Count,
            filtered.Lines.Count,
            categoryFiltered.FilteredSeparation,
            categoryFiltered.FilteredColumn,
            categoryFiltered.FilteredCurtain,
            categoryFiltered.FilteredHidden,
            categoryFiltered.FilteredThin,
            categoryFiltered.FilteredTemporary,
            categoryFiltered.DroppedLines,
            filtered.FilteredShort,
            filtered.FilteredSharedSmall,
            categoryFiltered.KeptInsulation,
            unresolved);

        return [.. filtered.Lines];
    }


    /// <summary>Кэш doc.GetElement по BoundaryElementId; общий для Collect и RoomBoundaryFilter.</summary>
    internal static Element? GetCachedElement(ElementId elementId, Document doc, Dictionary<ElementId, Element?> elementCache)
    {
        if (!elementCache.TryGetValue(elementId, out Element? element))
        {
            element = doc.GetElement(elementId);
            elementCache[elementId] = element;
        }

        return element;
    }


    // Ближайший BoundarySegment к midpoint кривой (допуск ElementMatchToleranceMm).
    private static ElementId ResolveElementId(Curve curve, IReadOnlyList<BoundarySegment> sourceSegments)
    {
        ElementId bestId = ElementId.InvalidElementId;
        XYZ midpoint = curve.Evaluate(0.5, true);
        double bestDistance = double.MaxValue;

        foreach (BoundarySegment segment in sourceSegments)
        {
            Curve segCurve = segment.GetCurve();

            IntersectionResult? projection = segCurve.Project(midpoint);

            if (projection is not null)
            {
                double distance = midpoint.DistanceTo(projection.XYZPoint);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestId = segment.ElementId;
                }
            }
        }

        return bestDistance <= _elementMatchTolerance ? bestId : ElementId.InvalidElementId;
    }


    // Регистрация полигона комнаты для расчёта внутренней нормали.
    private static void RegisterRoomPolygonFromCurveLoops(Room room, IList<CurveLoop> curveLoops)
    {
        List<List<XYZ>> loops = [.. curveLoops.Select(GeometryHelper.TessellateBoundaryLoop)];

        if (loops.Count > 0)
        {
            GeometryHelper.RegisterRoomPolygon(room, loops);
        }
    }


    // Тесселляция кривой контура в линейные сегменты.
    private static void AddTessellatedSegments(Room room, ElementId elementId, Curve curve, List<RoomBoundarySegment> segments)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            XYZ start = points[idx];
            XYZ end = points[idx + 1];

            if (start.IsAlmostEqualTo(end))
            {
                continue;
            }

            segments.Add(new RoomBoundarySegment(room, elementId, Line.CreateBound(start, end), [room]));
        }
    }



}

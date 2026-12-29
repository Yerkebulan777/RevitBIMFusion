using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>An element of a link model involved in the clash: its instance, element and link transform.</summary>
internal sealed record LinkedClashElement(RevitLinkInstance Instance, Element Element, Transform Transform);

internal sealed record FocusOpeningContext(Document Document, ClashIssue Issue, ClashOpeningSettings Settings,
    bool Diagnostic, ClashOpeningElement? PipeExpansion, bool? AllLayersClear);

internal sealed record FocusGeometryResult(Box3D FocusBox, ClashOverlayGeometry? Overlay, ClashOpeningPreview? OpeningPreview)
{
    public Element[] Neighbours { get; init; } = [];
}

internal sealed record FocusGeometryInput(
    string Clash,
    IReadOnlyList<Element> LocalElements,
    IReadOnlyList<LinkedClashElement> LinkedElements,
    Box3D? LocalBox,
    Box3D? ClashPoint,
    ClashFocusMode Mode,
    FocusOpeningContext OpeningContext);

/// <summary>
/// The focus pipeline of one clash: extracts local and linked solids, computes their intersection, sizes the focus
/// box and builds the overlay and the opening preview. Pure geometry work, no UI and no handler state.
/// </summary>
internal static class ClashFocusGeometry
{
    private const double ElementMarginMm = 1500.0;
    private const double ClashZoneMarginMm = 500.0;
    private const double MaxClearanceGapMm = 3000.0;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashFocusGeometry));

    public static FocusGeometryResult ComputeFocusGeometry(FocusGeometryInput input, long[] resolvedNeighbourIds)
    {
        double elementMarginFeet = UnitManager.MmToFoot(ElementMarginMm);
        double clashZoneMarginFeet = UnitManager.MmToFoot(ClashZoneMarginMm);
        double maxClearanceGapFeet = UnitManager.MmToFoot(MaxClearanceGapMm);

        var extracted = new List<ExtractedElementGeometry>();
        bool? intersects = null;

        try
        {
            if (input.LocalBox is not { } localBox)
            {
                return ComputePointFocus();
            }

            if (input.LinkedElements.Count > 0)
            {
                ClashPointGeometry? cached = input.OpeningContext.PipeExpansion?.PointGeometry;
                Box3D? linkedBox = null;
                var linkedSolids = new List<Solid>();
                var linkedMeshes = new List<(Mesh Mesh, Transform? Transform)>();

                foreach (LinkedClashElement linked in input.LinkedElements)
                {
                    if (ClashGeometryExtractor.TryGetHostBox(linked.Element, linked.Transform) is { } box)
                    {
                        linkedBox = linkedBox is { } current ? current.Union(box) : box;
                    }

                    ExtractedElementGeometry geom = cached?.Linked(linked) ?? Extract(linked.Element, linked.Transform);
                    linkedSolids.AddRange(geom.Solids);
                    linkedMeshes.AddRange(geom.Meshes);
                }

                var localSolids = new List<Solid>();
                bool localHasMeshes = false;
                foreach (Element localElement in input.LocalElements)
                {
                    ExtractedElementGeometry geom = cached?.Host ?? Extract(localElement);
                    localSolids.AddRange(geom.Solids);
                    if (geom.Meshes.Count > 0)
                    {
                        localHasMeshes = true;
                    }
                }

                using var fresh = cached is null ? ClashGeometryExtractor.TryComputeSolidIntersections(localSolids, linkedSolids) : null;
                var result = fresh ?? cached!.Intersection(input.LinkedElements[0]);
                Box3D? intersectionBox = IntersectionBox(result, localHasMeshes || linkedMeshes.Count != 0);
                Box3D focusBox = input.Mode == ClashFocusMode.ClashZone
                    ? ClashSectionBoxMath.ComputeFocusBox(localBox, linkedBox, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                    : localBox.Expand(elementMarginFeet);
                LogZone(localBox, linkedBox, intersectionBox, focusBox);
                ClashOverlayGeometry? overlay = ClashGeometryExtractor.BuildOverlayGeometry(linkedSolids, linkedMeshes, linkedBox, result.Solids, focusBox);

                ClashOpeningPreview? openingPreview = null;
                if (input.LocalElements.Count == 1 && input.LinkedElements.Count == 1)
                {
                    LinkedClashElement linked = input.LinkedElements[0];
                    openingPreview = BuildOpeningPreview(
                        (new ClashOpeningElement(input.LocalElements[0]), localSolids, localHasMeshes),
                        (new ClashOpeningElement(linked.Element, linked.Instance, linked.Transform), linkedSolids, linkedMeshes.Count > 0));
                }

                return new FocusGeometryResult(focusBox, overlay, openingPreview)
                {
                    Neighbours = input.OpeningContext.Diagnostic ? [] : ClashNeighbourSearch.FindLocalNeighbours(input, localSolids, linkedSolids, resolvedNeighbourIds),
                };
            }

            if (input.LocalElements.Count == 2)
            {
                Box3D? firstBox = ClashGeometryExtractor.TryGetHostBox(input.LocalElements[0]);
                Box3D? secondBox = ClashGeometryExtractor.TryGetHostBox(input.LocalElements[1]);
                if (firstBox is { } first && secondBox is { } second)
                {
                    ExtractedElementGeometry firstGeom = Extract(input.LocalElements[0]);
                    ExtractedElementGeometry secondGeom = Extract(input.LocalElements[1]);

                    using var result = ClashGeometryExtractor.TryComputeSolidIntersections(firstGeom.Solids, secondGeom.Solids);
                    Box3D? intersectionBox = IntersectionBox(result, firstGeom.Meshes.Count != 0 || secondGeom.Meshes.Count != 0);
                    Box3D focusBox = input.Mode == ClashFocusMode.ClashZone
                        ? ClashSectionBoxMath.ComputeFocusBox(first, second, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                        : localBox.Expand(elementMarginFeet);
                    LogZone(first, second, intersectionBox, focusBox);
                    ClashOverlayGeometry? overlay = result.Solids.Count > 0
                        ? ClashGeometryExtractor.BuildOverlayGeometry([], [], null, result.Solids, focusBox)
                        : null;

                    ClashOpeningPreview? openingPreview = BuildOpeningPreview(
                        (new ClashOpeningElement(input.LocalElements[0]), firstGeom.Solids, firstGeom.Meshes.Count > 0),
                        (new ClashOpeningElement(input.LocalElements[1]), secondGeom.Solids, secondGeom.Meshes.Count > 0));

                    return new FocusGeometryResult(focusBox, overlay, openingPreview);
                }
            }

            // Without the second element the report's clash point stands in for it; over 3 m away it still falls back to the whole element.
            if (input.Mode == ClashFocusMode.ClashZone && input.ClashPoint is { } point)
            {
                Box3D focusBox = ClashSectionBoxMath.ComputeFocusBox(localBox, point, null, clashZoneMarginFeet, maxClearanceGapFeet);
                LogZone(localBox, point, null, focusBox);
                return new FocusGeometryResult(focusBox, null, null);
            }
            if (input.Mode == ClashFocusMode.ClashZone)
            {
                _logger.LogWarning("Clash {Clash}: clash zone has no second element with geometry (local={Local}, linked={Linked}), zoom stays on the whole element",
                    input.Clash, input.LocalElements.Count, input.LinkedElements.Count);
            }
            return new FocusGeometryResult(localBox.Expand(elementMarginFeet), null, null);
        }
        finally
        {
            foreach (ExtractedElementGeometry item in extracted)
            {
                item.Dispose();
            }
        }

        ExtractedElementGeometry Extract(Element element, Transform? transform = null)
        {
            var geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(element, transform);
            extracted.Add(geometry);
            return geometry;
        }

        ClashOpeningPreview? BuildOpeningPreview(
            (ClashOpeningElement Opening, IReadOnlyList<Solid> Solids, bool HasMeshes) first,
            (ClashOpeningElement Opening, IReadOnlyList<Solid> Solids, bool HasMeshes) second)
        {
            FocusOpeningContext context = input.OpeningContext;
            if (context.Diagnostic)
            {
                return null;
            }
            // The solids stay keyed by the elements they were read from, so a swapped insulation host is measured afresh.
            ClashOpeningElement firstService = first.Opening.ForOpening();
            ClashOpeningElement secondService = context.PipeExpansion ?? second.Opening.ForOpening();
            var preExtracted = new PreExtractedClashSolids(
                first.Opening.Element, first.Solids, first.HasMeshes,
                second.Opening.Element, second.Solids, second.HasMeshes,
                intersects);
            var request = new OpeningPreviewRequest(context.Document, context.Issue, firstService, secondService,
                context.Settings, preExtracted, context.AllLayersClear);
            return ClashOpeningTask.TryBuildPreview(request);
        }

        Box3D? IntersectionBox(ClashGeometryExtractor.IntersectionResult result, bool hasMeshes)
        {
            intersects = hasMeshes ? null : result.Intersects;
            if (intersects != true)
            {
                return null;
            }
            Box3D? box = null;
            foreach (Solid piece in result.Solids)
            {
                if (ClashGeometryExtractor.TrySolidBounds(piece) is not { } bounds)
                {
                    intersects = null;
                    return null;
                }
                box = box is { } current ? current.Union(bounds) : bounds;
            }
            return box;
        }

        FocusGeometryResult ComputePointFocus()
        {
            Box3D point = input.ClashPoint!.Value;
            if (input.LinkedElements.Count > 0)
            {
                Box3D? linkedBox = null;
                var linkedSolids = new List<Solid>();
                var linkedMeshes = new List<(Mesh Mesh, Transform? Transform)>();

                foreach (LinkedClashElement linked in input.LinkedElements)
                {
                    if (ClashGeometryExtractor.TryGetHostBox(linked.Element, linked.Transform) is { } box)
                    {
                        linkedBox = linkedBox is { } current ? current.Union(box) : box;
                    }

                    ExtractedElementGeometry geom = Extract(linked.Element, linked.Transform);
                    linkedSolids.AddRange(geom.Solids);
                    linkedMeshes.AddRange(geom.Meshes);
                }

                Box3D focus = input.Mode == ClashFocusMode.ClashZone
                    ? ClashSectionBoxMath.ComputeFocusBox(point, linkedBox, null, clashZoneMarginFeet, maxClearanceGapFeet)
                    : point.Expand(elementMarginFeet);
                ClashOverlayGeometry? overlay = ClashGeometryExtractor.BuildOverlayGeometry(linkedSolids, linkedMeshes, linkedBox, [], focus);
                LogPointZone(point, linkedBox, focus);
                return new FocusGeometryResult(focus, overlay, null);
            }

            Box3D pointFocus = point.Expand(input.Mode == ClashFocusMode.ClashZone ? clashZoneMarginFeet : elementMarginFeet);
            LogPointZone(point, null, pointFocus);
            return new FocusGeometryResult(pointFocus, null, null);
        }

        void LogPointZone(Box3D point, Box3D? second, Box3D focus)
        {
            if (input.Mode != ClashFocusMode.ClashZone)
            {
                return;
            }

            _logger.LogInformation(
                "Clash {Clash} point zone (mm, X × Y × Z): point={Point}, second={Second}, focus={Focus}",
                input.Clash, ClashGeometryBounds.DescribeMm(point), ClashGeometryBounds.DescribeMm(second), ClashGeometryBounds.DescribeMm(focus));
        }

        void LogZone(Box3D first, Box3D? second, Box3D? intersection, Box3D focus)
        {
            if (input.Mode != ClashFocusMode.ClashZone)
            {
                return;
            }

            // ComputeFocusBox returns exactly this box when it found no solid intersection, box overlap or bridge within 3 m.
            bool wholeElement = focus == first.Expand(UnitManager.MmToFoot(ClashZoneMarginMm));
            _logger.Log(wholeElement ? LogLevel.Warning : LogLevel.Information,
                "Clash {Clash} zone{Fallback} (mm, X × Y × Z): solidIntersection={Intersection}, first={First}, second={Second}, focus={Focus}",
                input.Clash, wholeElement ? " fell back to the whole first element" : "",
                intersects is null ? "unknown" : ClashGeometryBounds.DescribeMm(intersection), ClashGeometryBounds.DescribeMm(first), ClashGeometryBounds.DescribeMm(second), ClashGeometryBounds.DescribeMm(focus));
        }
    }
}

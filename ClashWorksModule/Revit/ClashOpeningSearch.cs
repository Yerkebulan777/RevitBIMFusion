using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using Candidate = ClashWorksModule.Core.ClashOpeningDecision.Candidate<Autodesk.Revit.DB.Element>;

namespace ClashWorksModule.Revit;

/// <summary>
/// What the search for an existing task or opening is given. <see cref="Required"/> is the box the clash needs in the
/// opening axes of <see cref="Frame"/>; <see cref="PhaseId"/> is the phase of the view the clash is shown on.
/// </summary>
internal sealed record ExistingTargetQuery(
    string Clash,
    Document Document,
    ClashOpeningElement Host,
    ClashOpeningMode Mode,
    IReadOnlyCollection<ElementId> TaskFamilies,
    IReadOnlyList<string> PairKeys,
    Transform Frame,
    (double Min, double Max) Depth,
    Box3D Required,
    double MergeGapFeet,
    ElementId? PhaseId)
{
    public bool IsWall => Host.Element is Wall;
}

/// <summary>Reads existing tasks and openings from Revit in the opening axes.</summary>
internal static class ClashOpeningSearch
{
    public const string PairField = "SourceHostPair";

    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const double SpatialSearchPaddingFeet = 1.0;
    private const string SchemaName = "RevitBIMFusionClashOpeningTask";

    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningSearch));
    private static readonly Guid _schemaId = new("625f915e-d269-4498-8cb5-df72ad6a1453");

    // GloryHole's shared parameters: read from the tasks GloryHole placed, written when ClashWorks corrects one.
    public static readonly Guid WidthId = new("8f2e4f93-9472-4941-a65d-0ac468fd6a5d");
    public static readonly Guid HeightId = new("da753fe3-ecfa-465b-9a2c-02f55d0c2ff1");
    public static readonly Guid ThicknessId = new("293f055d-6939-4611-87b7-9a50d0c1f50e");
    public static readonly Guid DiameterId = new("9b679ab7-ea2e-49ce-90ab-0549d5aa36ff");
    public static readonly Guid BaseLevelId = new("9f5f7e49-616e-436f-9acc-5305f34b6933");
    public static readonly Guid OffsetId = new("515dc061-93ce-40e4-859a-e29224d80a10");
    public static readonly Guid LoadBearingId = new("755e4dbe-bf9c-4a6c-abf4-0aed4cb80a17");

    public static IEnumerable<Candidate> FindCandidates(ExistingTargetQuery query)
    {
        using Transform toOpening = query.Frame.Inverse;
        using Schema? schema = Schema.Lookup(_schemaId);
        var keySet = new HashSet<string>(query.PairKeys, StringComparer.Ordinal);
        if (schema is not null && FindTagged(query, schema, keySet, toOpening) is { } tagged)
        {
            yield return tagged;
            yield break;
        }

        IEnumerable<Candidate> nearby = query.Mode == ClashOpeningMode.Task
            ? FindNearbyTasks(query, toOpening)
            : FindNearbyOpenings(query, toOpening);
        foreach (Candidate candidate in nearby)
        {
            yield return candidate;
        }
    }

    // A task or opening tagged with a pair of this clash is this clash's own, wherever it stands.
    private static Candidate? FindTagged(ExistingTargetQuery query, Schema schema, HashSet<string> keySet, Transform toOpening)
    {
        if (query.Mode == ClashOpeningMode.Task)
        {
            // Every task family of the model is searched, also before the bundled one is loaded: a task placed by GloryHole
            // or by hand must not get a duplicate.
            if (FindTaggedTask(query.Document, schema, query.TaskFamilies, keySet) is not { } tagged)
            {
                return null;
            }
            bool round = IsRoundTask(tagged.Element);
            Box3D? box = ReadTaskBounds(tagged.Element, query.Frame, toOpening, query.IsWall, round).Box;
            return new Candidate(tagged.Element, box, round, TaggedForClash: true, HasOtherPairs: tagged.HasOtherPairs);
        }

        if (FindTaggedOpening(query.Document, schema, query.Host.Element.Id, keySet) is not { } taggedOpening)
        {
            return null;
        }
        Box3D? openingBox = ReadExistingOpeningBox(taggedOpening.Element, query.Frame, toOpening, query.Depth, query.IsWall);
        return new Candidate(taggedOpening.Element, openingBox, TaggedForClash: true, HasOtherPairs: taggedOpening.HasOtherPairs);
    }

    private static (FamilyInstance Element, bool HasOtherPairs)? FindTaggedTask(Document document, Schema schema, IReadOnlyCollection<ElementId> taskFamilies, HashSet<string> keySet)
    {
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        List<FamilyInstance> tagged = collector
            .WherePasses(storageFilter)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .ToList();
        List<FamilyInstance> candidates = tagged.Where(instance => taskFamilies.Contains(instance.Symbol.Family.Id)).ToList();
        return FindTaggedElement(candidates, schema, keySet);
    }

    private static (Element Element, bool HasOtherPairs)? FindTaggedOpening(Document document, Schema schema, ElementId hostId, HashSet<string> keySet)
    {
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        List<Element> candidates = collector
            .WherePasses(classFilter)
            .WherePasses(storageFilter)
            .Where(element => IsOpeningOnHost(element, hostId))
            .ToList();
        return FindTaggedElement(candidates, schema, keySet);
    }

    private static IEnumerable<Candidate> FindNearbyTasks(ExistingTargetQuery query, Transform toOpening)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, query.MergeGapFeet + SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);
        List<string> ignored = [];

        foreach (FamilyInstance candidate in collector.OfClass(typeof(FamilyInstance)).WherePasses(bboxFilter).Cast<FamilyInstance>())
        {
            if (!query.TaskFamilies.Contains(candidate.Symbol.Family.Id))
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(candidate.Id);
            string family = candidate.Symbol.FamilyName;
            if (!IsInCurrentContext(candidate, query.PhaseId))
            {
                ignored.Add($"{id} ({family}): another design option or absent in the view phase");
                continue;
            }

            bool round = IsRoundTask(candidate);
            (Box3D? box, string? rejection) = ReadTaskBounds(candidate, query.Frame, toOpening, query.IsWall, round);
            if (box is { } existingBox)
            {
                yield return new Candidate(candidate, existingBox, round);
            }
            else
            {
                ignored.Add($"{id} ({family}): {rejection ?? "box unreadable (misaligned, no solid body or size parameters)"}");
            }
        }

        if (ignored.Count > 0)
        {
            _logger.LogInformation("Clash {Clash}: tasks not taken into account: {Ignored}", query.Clash, string.Join("; ", ignored));
        }
    }

    private static IEnumerable<Candidate> FindNearbyOpenings(ExistingTargetQuery query, Transform toOpening)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, query.MergeGapFeet + SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);

        ElementId hostId = query.Host.Element.Id;
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        foreach (Element candidate in collector.WherePasses(classFilter).WherePasses(bboxFilter))
        {
            if (!IsOpeningOnHost(candidate, hostId) || ReadExistingOpeningBox(candidate, query.Frame, toOpening, query.Depth, query.IsWall) is not { } existingBox)
            {
                continue;
            }
            yield return new Candidate(candidate, existingBox);
        }
    }

    /// <summary>Level-based task families of this host kind (wall or slab) that the model holds: the bundled one and GloryHole's.</summary>
    public static ElementId[] FindTaskFamilies(Document document, bool isWall)
    {
        string[] names = ClashOpeningTaskFamilies.Names(isWall);
        using var collector = new FilteredElementCollector(document);
        List<Family> families = collector.OfClass(typeof(Family)).Cast<Family>().ToList();

        List<ElementId> found = [];
        foreach (Family family in families)
        {
            if (Array.IndexOf(names, family.Name) >= 0 && family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
            {
                found.Add(family.Id);
            }
        }
        return found.ToArray();
    }

    /// <summary>
    /// As in GloryHole, a task matched by geometry rather than by a ClashWorks tag must belong to the model state being
    /// edited: not to another design option (the main model is part of every option) and present there in the phase of the
    /// view the clash is shown on, new or existing. Otherwise an opening of another option or phase would pass for this clash's.
    /// </summary>
    private static bool IsInCurrentContext(Element element, ElementId? phaseId)
    {
        ElementId option = element.DesignOption?.Id ?? ElementId.InvalidElementId;
        if (option != ElementId.InvalidElementId && option != (DesignOption.GetActiveDesignOptionId(element.Document) ?? ElementId.InvalidElementId))
        {
            return false;
        }

        // An element without phases is there in all of them; a view without a phase shows all of them.
        return phaseId is null
            || element.get_Parameter(BuiltInParameter.PHASE_CREATED) is null
            || element.GetPhaseStatus(phaseId) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New;
    }

    // A round task has a diameter in place of width and height.
    public static (Box3D? Box, string? Rejection) ReadTaskBounds(FamilyInstance task, Transform frame, Transform toOpening, bool isWall, bool isRound) =>
        isRound ? ReadRoundTask(task, frame, toOpening, isWall) : (ReadTaskBox(task, frame, toOpening, isWall), null);

    /// <summary>
    /// GloryHole's round task as the square bounding its circle, in the opening axes, with its depth along the host; the
    /// reason when it cannot be read.
    /// A circle has no in-plane axis, so only what the opening cuts along is checked: facing across the wall, upright for a slab.
    /// As GloryHole places it, the insertion point is the circle centre at the wall's mid-depth, and the top face centre in a slab.
    /// </summary>
    private static (Box3D? Box, string? Rejection) ReadRoundTask(FamilyInstance task, Transform frame, Transform toOpening, bool isWall)
    {
        if (task.Location is not LocationPoint point)
        {
            return (null, "no insertion point");
        }

        using Transform transform = task.GetTransform();
        bool upright = transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance);
        bool across = !isWall || Math.Abs(task.FacingOrientation.DotProduct(frame.BasisZ)) >= 1 - Tolerance;
        if (!upright || !across)
        {
            return (null, "tilted or not across the host");
        }

        double diameter = ReadLength(task, DiameterId);
        double depth = ReadLength(task, ThicknessId);
        if (!(diameter > 0 && depth > 0))
        {
            return (null, "no diameter or thickness value");
        }

        XYZ local = toOpening.OfPoint(point.Point);
        double radius = diameter / 2;
        double centerDepth = isWall ? local.Z : local.Z - depth;
        return (new Box3D(local.X - radius, local.Y - radius, centerDepth - depth / 2, local.X + radius, local.Y + radius, centerDepth + depth / 2), null);
    }

    public static bool IsRoundTask(FamilyInstance task) => ClashOpeningTaskFamilies.IsRound(task.Symbol.FamilyName);

    public static bool IsBundledTask(FamilyInstance task) => task.Symbol.FamilyName == ClashOpeningTaskFamilies.BundledName;

    private static bool IsOpeningOnHost(Element element, ElementId hostId) =>
        element is Opening opening ? opening.Host?.Id == hostId : ClashOpeningHostedFamily.IsOnHost(element, hostId);

    public static Box3D? ReadExistingOpeningBox(Element element, Transform frame, Transform toOpening, (double Min, double Max) depth, bool isWall) => element switch
    {
        FamilyInstance instance => ClashOpeningHostedFamily.ReadBox(instance, frame, toOpening, depth),
        Opening opening => ReadOpeningBox(opening, toOpening, depth, isWall),
        _ => null,
    };

    /// <summary>
    /// A rectangular task as the box it opens, in the opening axes; null when it is turned away from the host or has no size to read.
    /// </summary>
    private static Box3D? ReadTaskBox(FamilyInstance task, Transform frame, Transform toOpening, bool isWall)
    {
        if (task.Location is not LocationPoint point)
        {
            return null;
        }
        using Transform transform = task.GetTransform();
        XYZ facing = isWall ? frame.BasisZ : frame.BasisY;
        if (task.HandOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance
            || task.FacingOrientation.CrossProduct(facing).GetLength() > Tolerance
            || !transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance))
        {
            return null;
        }

        if (IsBundledTask(task))
        {
            return ClashOpeningGeometry.MeasureTask(task, toOpening);
        }

        double width = ReadLength(task, WidthId);
        double height = ReadLength(task, HeightId);
        double thickness = ReadLength(task, ThicknessId);
        if (!(width > 0 && height > 0 && thickness > 0))
        {
            return null;
        }
        XYZ local = toOpening.OfPoint(point.Point);
        double minY = isWall ? local.Y : local.Y - height / 2;
        double minZ = isWall ? local.Z - thickness / 2 : local.Z - thickness;
        return new Box3D(local.X - width / 2, minY, minZ, local.X + width / 2, minY + height, minZ + thickness);
    }

    private static Box3D? ReadOpeningBox(Opening opening, Transform toOpening, (double Min, double Max) depth, bool isWall)
    {
        if (isWall)
        {
            if (!opening.IsRectBoundary || opening.BoundaryRect is not { Count: >= 2 } rect)
            {
                return null;
            }
            XYZ a = toOpening.OfPoint(rect[0]);
            XYZ b = toOpening.OfPoint(rect[1]);
            return new Box3D(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                depth.Min,
                Math.Max(a.X, b.X),
                Math.Max(a.Y, b.Y),
                depth.Max);
        }

        using CurveArray? curves = opening.BoundaryCurves;
        if (curves is not { Size: 4 })
        {
            return null;
        }

        var endpoints = new (double X, double Y, double Z)[8];
        int xAlignedCount = 0;
        int yAlignedCount = 0;
        int idx = 0;

        foreach (Curve curve in curves)
        {
            using (curve)
            {
                if (curve is not Line { IsBound: true } line)
                {
                    return null;
                }

                XYZ start = toOpening.OfPoint(line.GetEndPoint(0));
                XYZ end = toOpening.OfPoint(line.GetEndPoint(1));
                double dx = Math.Abs(end.X - start.X);
                double dy = Math.Abs(end.Y - start.Y);
                if (dx <= Tolerance && dy > Tolerance)
                {
                    yAlignedCount++;
                }
                else if (dy <= Tolerance && dx > Tolerance)
                {
                    xAlignedCount++;
                }
                else
                {
                    return null;
                }

                endpoints[idx++] = (start.X, start.Y, depth.Min);
                endpoints[idx++] = (end.X, end.Y, depth.Max);
            }
        }

        if (xAlignedCount != 2 || yAlignedCount != 2)
        {
            return null;
        }

        Box3D raw = Box3D.FromPoints(endpoints);
        if (raw.MaxX - raw.MinX <= Tolerance || raw.MaxY - raw.MinY <= Tolerance)
        {
            return null;
        }
        foreach ((double x, double y, _) in endpoints)
        {
            bool onX = Math.Abs(x - raw.MinX) <= Tolerance || Math.Abs(x - raw.MaxX) <= Tolerance;
            bool onY = Math.Abs(y - raw.MinY) <= Tolerance || Math.Abs(y - raw.MaxY) <= Tolerance;
            if (!onX || !onY)
            {
                return null;
            }
        }
        return new Box3D(raw.MinX, raw.MinY, depth.Min, raw.MaxX, raw.MaxY, depth.Max);
    }

    /// <summary>Another task of the same family opening the same box as the one just placed: what a duplicate amounts to.</summary>
    public static FamilyInstance? FindSpatialDuplicateTask(Document document, FamilyInstance task, Transform frame, Box3D actual, bool isWall)
    {
        using Transform toOpening = frame.Inverse;
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(frame, actual, SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(document);

        ElementId familyId = task.Symbol.Family.Id;
        var position = (LocationPoint)task.Location;
        foreach (FamilyInstance candidate in collector
            .OfCategoryId(task.Category.Id)
            .OfClass(typeof(FamilyInstance))
            .WherePasses(bboxFilter)
            .Cast<FamilyInstance>())
        {
            if (candidate.Id == task.Id
                || candidate.Symbol.Family.Id != familyId
                || ReadTaskBox(candidate, frame, toOpening, isWall) is not { } existing)
            {
                continue;
            }
            if (ClashOpeningSizing.Covers(existing, actual) || ((LocationPoint)candidate.Location).Point.DistanceTo(position.Point) <= Tolerance)
            {
                return candidate;
            }
        }
        return null;
    }

    private static (T Element, bool HasOtherPairs)? FindTaggedElement<T>(IEnumerable<T> candidates, Schema schema, HashSet<string> pairKeys) where T : Element
    {
        foreach (T candidate in candidates)
        {
            IReadOnlyList<string> storedKeys = ReadStoredPairKeys(candidate, schema);
            bool matched = false;
            bool hasOther = false;
            foreach (string storedKey in storedKeys)
            {
                if (pairKeys.Contains(storedKey))
                {
                    matched = true;
                }
                else
                {
                    hasOther = true;
                }
            }
            if (matched)
            {
                return (candidate, hasOther);
            }
        }
        return null;
    }

    public static IReadOnlyList<string> ReadStoredPairKeys(Element element, Schema schema)
    {
        using Entity entity = element.GetEntity(schema);
        return entity.IsValid()
            ? ClashOpeningSizing.ParseStoredPairs(entity.Get<string>(PairField))
            : [];
    }

    public static Schema GetOrCreateSchema() => Schema.Lookup(_schemaId) ?? CreateSchema();

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, SchemaName);
        using FieldBuilder pair = builder.AddSimpleField(PairField, typeof(string));
        return builder.Finish();
    }

    public static double ReadLength(FamilyInstance task, Guid id) =>
        task.get_Parameter(id) is { StorageType: StorageType.Double } parameter ? parameter.AsDouble() : double.NaN;

    /// <summary>In-plane drift of a straight pipe's axis across <paramref name="hostDepth"/>; null for anything else.</summary>
    public static ClashOpeningPipeDrift? MeasurePipeDrift(ClashOpeningElement source, Transform toOpening, double hostDepth)
    {
        if (source.Element is not Pipe { Location: LocationCurve { Curve: Line line } })
        {
            return null;
        }
        XYZ axis = toOpening.OfVector(source.ToProject?.OfVector(line.Direction) ?? line.Direction);
        double cosTilt = Math.Abs(axis.Z);
        return cosTilt <= Tolerance
            ? null
            : new ClashOpeningPipeDrift(axis.X / cosTilt * hostDepth, axis.Y / cosTilt * hostDepth, cosTilt);
    }

    /// <summary>One existing task or opening for the log: id, family, how it was found and its box in the opening axes.</summary>
    public static string Describe(Candidate? match)
    {
        if (match is null)
        {
            return "none";
        }

        Element existing = match.Element;
        string family = existing is FamilyInstance instance ? instance.Symbol.FamilyName : "Opening";
        string box = match.Box is { } value ? ClashGeometryBounds.DescribeMm(value) : "box unreadable";
        string kind = "tagged for this clash";
        if (!match.TaggedForClash)
        {
            using Schema? schema = Schema.Lookup(_schemaId);
            kind = schema is not null && ReadStoredPairKeys(existing, schema).Count > 0 ? "tagged for other clashes" : "no tag";
        }
        return $"{ElementIdHelper.GetRaw(existing.Id)} ({family}, {kind}, {box})";
    }
}

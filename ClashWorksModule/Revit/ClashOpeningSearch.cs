using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using Candidate = ClashWorksModule.Core.ClashOpeningDecision.Candidate<Autodesk.Revit.DB.Element>;

namespace ClashWorksModule.Revit;

/// <summary>
/// What the search for an existing task or opening is given. <see cref="Required"/> is the box the clash needs in the
/// opening axes of <see cref="Frame"/>; <see cref="TaskFamily"/> is the bundled task family when the model holds it.
/// </summary>
internal sealed record ExistingTargetQuery(
    string Clash,
    Document Document,
    ClashOpeningElement Host,
    ClashOpeningMode Mode,
    ElementId? TaskFamily,
    IReadOnlyList<string> PairKeys,
    Transform Frame,
    (double Min, double Max) Depth,
    Box3D Required,
    double MergeGapFeet)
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
            if (FindTaggedTask(query.Document, schema, query.TaskFamily, keySet) is not { } tagged)
            {
                return null;
            }
            LogTaggedOutOfContext(query, tagged.Element);
            Box3D? box = ReadTaskBox(tagged.Element, query.Frame, toOpening, query.IsWall);
            return new Candidate(tagged.Element, box, TaggedForClash: true, HasOtherPairs: tagged.HasOtherPairs);
        }

        if (FindTaggedOpening(query.Document, schema, query.Host.Element.Id, keySet) is not { } taggedOpening)
        {
            return null;
        }
        LogTaggedOutOfContext(query, taggedOpening.Element);
        Box3D? openingBox = ReadExistingOpeningBox(taggedOpening.Element, query.Frame, toOpening, query.Depth, query.IsWall);
        return new Candidate(taggedOpening.Element, openingBox, TaggedForClash: true, HasOtherPairs: taggedOpening.HasOtherPairs);
    }

    private static void LogTaggedOutOfContext(ExistingTargetQuery query, Element element)
    {
        if (IsInCurrentContext(element))
        {
            return;
        }
        string option = element.DesignOption?.Name ?? "main";
        _logger.LogWarning(
            "Clash {Clash}: tagged {Mode} {Id} is outside the active design option (designOption={Option})",
            query.Clash,
            query.Mode,
            ElementIdHelper.GetRaw(element.Id),
            option);
    }

    private static (FamilyInstance Element, bool HasOtherPairs)? FindTaggedTask(Document document, Schema schema, ElementId? taskFamily, HashSet<string> keySet)
    {
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        List<FamilyInstance> tagged = collector
            .WherePasses(storageFilter)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .ToList();
        List<FamilyInstance> candidates = tagged.Where(instance => taskFamily is { } family && instance.Symbol.Family.Id == family).ToList();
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
            if (query.TaskFamily is not { } familyId || candidate.Symbol.Family.Id != familyId)
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(candidate.Id);
            string family = candidate.Symbol.FamilyName;
            if (!IsInCurrentContext(candidate))
            {
                ignored.Add($"{id} ({family}): another design option");
                continue;
            }

            if (ReadTaskBox(candidate, query.Frame, toOpening, query.IsWall) is { } existingBox)
            {
                yield return new Candidate(candidate, existingBox);
            }
            else
            {
                ignored.Add($"{id} ({family}): box unreadable (misaligned or no solid body)");
            }
        }

        if (ignored.Count > 0)
        {
            _logger.LogInformation("Clash {Clash}: tasks not taken into account: {Ignored}", query.Clash, string.Join("; ", ignored));
        }
    }

    /// <summary>
    /// A task of a legacy GloryHole family near the required box: earlier plugin builds placed it and the current
    /// families cannot update or merge it, so its presence blocks creating a bundled task over it.
    /// </summary>
    public static FamilyInstance? FindNearbyLegacyTask(ExistingTargetQuery query)
    {
        using Transform toOpening = query.Frame.Inverse;
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);
        foreach (FamilyInstance candidate in collector.OfClass(typeof(FamilyInstance)).WherePasses(bboxFilter).Cast<FamilyInstance>())
        {
            if (!ClashOpeningLegacyTasks.IsLegacyFamilyName(candidate.Symbol.FamilyName)
                || !IsInCurrentContext(candidate))
            {
                continue;
            }

            if (ReadTaskBox(candidate, query.Frame, toOpening, query.IsWall) is { } box)
            {
                _logger.LogInformation("Clash {Clash}: legacy task {Id} ({Family}) occupies the spot",
                    query.Clash, ElementIdHelper.GetRaw(candidate.Id), candidate.Symbol.FamilyName);
                return candidate;
            }
        }
        return null;
    }

    private static IEnumerable<Candidate> FindNearbyOpenings(ExistingTargetQuery query, Transform toOpening)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(query.Frame, query.Required, query.MergeGapFeet + SpatialSearchPaddingFeet);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(query.Document);

        ElementId hostId = query.Host.Element.Id;
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        List<string> ignored = [];
        List<string> outOfContext = [];
        foreach (Element candidate in collector.WherePasses(classFilter).WherePasses(bboxFilter))
        {
            if (!IsOpeningOnHost(candidate, hostId))
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(candidate.Id);
            string family = candidate is FamilyInstance instance ? instance.Symbol.FamilyName : "Opening";
            if (ReadExistingOpeningBox(candidate, query.Frame, toOpening, query.Depth, query.IsWall) is not { } existingBox)
            {
                ignored.Add($"{id} ({family}): box unreadable");
                continue;
            }

            if (!IsInCurrentContext(candidate))
            {
                string option = candidate.DesignOption?.Name ?? "main";
                outOfContext.Add($"{id} ({family}, designOption={option})");
            }
            yield return new Candidate(candidate, existingBox);
        }

        if (ignored.Count > 0)
        {
            _logger.LogInformation("Clash {Clash}: openings not taken into account: {Ignored}", query.Clash, string.Join("; ", ignored));
        }
        if (outOfContext.Count > 0)
        {
            _logger.LogWarning("Clash {Clash}: nearby openings outside active design option: {OutOfContext}", query.Clash, string.Join("; ", outOfContext));
        }
    }

    /// <summary>The bundled task family when the model holds it; its instances are the tasks a plan compares with.</summary>
    public static ElementId? FindTaskFamily(Document document) =>
        FamilyHelper.FindFamily(document, ClashOpeningTask.TaskFamilyName)?.Id;

    /// <summary>
    /// A task matched by geometry rather than by a ClashWorks tag must belong to the active design option
    /// (the main model is part of every option).
    /// </summary>
    internal static bool IsInCurrentContext(Element element)
    {
        ElementId option = element.DesignOption?.Id ?? ElementId.InvalidElementId;
        return option == ElementId.InvalidElementId
            || option == (DesignOption.GetActiveDesignOptionId(element.Document) ?? ElementId.InvalidElementId);
    }

    private static bool IsOpeningOnHost(Element element, ElementId hostId) =>
        element is Opening opening ? opening.Host?.Id == hostId : ClashOpeningHostedFamily.IsOnHost(element, hostId);

    public static Box3D? ReadExistingOpeningBox(Element element, Transform frame, Transform toOpening, (double Min, double Max) depth, bool isWall) => element switch
    {
        FamilyInstance instance => ClashOpeningHostedFamily.ReadBox(instance, frame, toOpening, depth),
        Opening opening => ReadOpeningBox(opening, toOpening, depth, isWall),
        _ => null,
    };

    /// <summary>
    /// A task as the box it opens, in the opening axes; null when it is turned away from the host or has no solid body.
    /// </summary>
    public static Box3D? ReadTaskBox(FamilyInstance task, Transform frame, Transform toOpening, bool isWall)
    {
        if (task.Location is not LocationPoint)
        {
            return null;
        }
        using Transform transform = task.GetTransform();
        // Width runs along the family's facing, «Толщина» along its hand.
        XYZ depth = isWall ? frame.BasisZ : frame.BasisY;
        if (task.HandOrientation.CrossProduct(depth).GetLength() > Tolerance
            || task.FacingOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance
            || !transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance))
        {
            return null;
        }
        return ClashOpeningGeometry.MeasureTask(task, toOpening);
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

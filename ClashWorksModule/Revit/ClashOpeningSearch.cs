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
    double MergeGapFeet,
    Box3D? HostBox)
{
    public bool IsWall => Host.Element is Wall;

    // Tagged and spatial searches share this snapshot for one plan only.
    public Lazy<HashSet<ElementId>> Inserts { get; } = new(() =>
        Host.Element is HostObject host ? [.. host.FindInserts(true, true, true, true)] : []);
}

/// <summary>A family of a link that may be a task.</summary>
internal sealed record LinkedTask(long Id, string LinkName, string FamilyName, string Key);

internal readonly record struct FoundLinkedTask(LinkedTask Task, Box3D Box, bool MeetsHost);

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
        Candidate? tagged = schema is null ? null : FindTagged(query, schema, keySet, toOpening);
        if (tagged is not null)
        {
            yield return tagged;
        }

        // The neighbours are listed beside a tagged one too: the plan takes them in.
        // shortcut: only the search box around the clash is seen, so a longer chain of neighbours takes another press.
        IEnumerable<Candidate> nearby = query.Mode == ClashOpeningMode.Task
            ? FindNearbyTasks(query, toOpening)
            : FindNearbyOpenings(query, toOpening);
        foreach (Candidate candidate in nearby)
        {
            if (candidate.Element.Id != tagged?.Element.Id)
            {
                yield return candidate;
            }
        }
    }

    /// <summary>
    /// The elements of loaded links near <paramref name="searchBox"/> that have the shape of a task, whatever they are
    /// named, with their boxes in the opening axes.
    /// </summary>
    public static List<FoundLinkedTask> FindLinkedTasks(ExistingTargetQuery query, Box3D searchBox, IReadOnlyList<Solid>? hostSolids = null)
    {
        List<FoundLinkedTask> found = [];
        // Searched links and their elements inside the search box; other categories and farther ones are not listed.
        List<string> searchTrace = [];
        using Transform toOpening = query.Frame.Inverse;
        using var categories = new ElementMulticategoryFilter(
            [BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_MechanicalEquipment]);
        foreach ((RevitLinkInstance link, Document linked) in LinkHelper.EnumerateLoadedLinks(query.Document))
        {
            using Transform toProject = link.GetTotalTransform();
            using Transform toLink = toProject.Inverse;
            using Transform frameInLink = toLink.Multiply(query.Frame);
            using Outline outline = ClashOpeningGeometry.BuildSearchOutline(frameInLink, searchBox, SpatialSearchPaddingFeet);
            using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
            using var collector = new FilteredElementCollector(linked);
            searchTrace.Add($"link {ElementIdHelper.GetRaw(link.Id)} «{linked.Title}»");

            foreach (Element candidate in collector
                .WherePasses(categories)
                .WhereElementIsNotElementType()
                .WherePasses(bboxFilter))
            {
                long id = ElementIdHelper.GetRaw(candidate.Id);
                string family = candidate is FamilyInstance instance ? instance.Symbol.FamilyName : candidate.Name;
                if (!CheckLinkedTaskCandidate(candidate, primaryOptionOnly: true, out string? skipReason))
                {
                    searchTrace.Add($"{id} ({family}): {skipReason}");
                }
                else if (MeasureCuboidSolid(candidate, toProject, toOpening, hostSolids) is not { } measured)
                {
                    searchTrace.Add($"{id} ({family}): not one box-shaped solid along the opening axes");
                }
                else if (!ClashOpeningDecision.IsHostsTask(measured.Box, query.Depth))
                {
                    searchTrace.Add($"{id} ({family}): task of another wall or slab");
                }
                else
                {
                    searchTrace.Add($"{id} ({family}): {ClashGeometryBounds.DescribeMm(measured.Box)}");
                    string key = PairKey(new ClashOpeningElement(candidate, link), query.Host);
                    found.Add(new FoundLinkedTask(new LinkedTask(id, linked.Title, family, key), measured.Box, measured.MeetsHost));
                }
            }
        }
        if (searchTrace.Count > 0)
        {
            _logger.LogInformation(
                "Clash {Clash}: link task search (host depth {Min}..{Max} mm): {Seen}",
                query.Clash, UnitManager.FootToWholeMm(query.Depth.Min), UnitManager.FootToWholeMm(query.Depth.Max), string.Join("; ", searchTrace));
        }
        return found;
    }

    public static Box3D? TryMeasureLinkedTask(ClashOpeningElement source, Transform frame, bool primaryOptionOnly)
    {
        if (source.ToProject is not { } toProject || !CheckLinkedTaskCandidate(source.Element, primaryOptionOnly, out _))
        {
            return null;
        }
        using Transform toOpening = frame.Inverse;
        return MeasureCuboidSolid(source.Element, toProject, toOpening, hostSolids: null)?.Box;
    }

    private static bool CheckLinkedTaskCandidate(Element element, bool primaryOptionOnly, out string? skipReason)
    {
        if (primaryOptionOnly && element.DesignOption is { IsPrimary: false })
        {
            skipReason = "secondary design option";
            return false;
        }
        if (ClashOpeningGeometry.HasConnectors(element))
        {
            skipReason = "has connectors";
            return false;
        }
        skipReason = null;
        return true;
    }

    private static (Box3D Box, bool MeetsHost)? MeasureCuboidSolid(Element element, Transform toProject, Transform toOpening, IReadOnlyList<Solid>? hostSolids)
    {
        using ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(element, toProject);
        Solid[] solids = [.. geometry.Solids.Where(solid => solid.Volume > ClashOpeningGeometry.MinimumIntersectionVolume)];
        if (solids is not [{ Faces.Size: 6 } body] || ClashGeometryBounds.MeasureSolids(solids, toOpening) is not { } box)
        {
            return null;
        }
        double boxVolume = (box.MaxX - box.MinX) * (box.MaxY - box.MinY) * (box.MaxZ - box.MinZ);
        if (Math.Abs(boxVolume - body.Volume) > 0.01 * boxVolume)
        {
            return null;
        }
        bool meetsHost = hostSolids is not null && ClashOpeningGeometry.TryIntersectsHost([body], hostSolids);
        return (box, meetsHost);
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
            LogTaggedOutOfContext(query, tagged);
            Box3D? box = ReadTaskBox(tagged, query.Frame, toOpening, query.IsWall);
            return new Candidate(tagged, box, TaggedForClash: true);
        }

        if (FindTaggedOpening(query, schema, keySet) is not { } taggedOpening)
        {
            return null;
        }
        LogTaggedOutOfContext(query, taggedOpening);
        Box3D? openingBox = ReadExistingOpeningBox(taggedOpening, query.Frame, toOpening, query.Depth, query.IsWall);
        return new Candidate(taggedOpening, openingBox, TaggedForClash: true);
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

    private static FamilyInstance? FindTaggedTask(Document document, Schema schema, ElementId? taskFamily, HashSet<string> keySet)
    {
        if (taskFamily is null)
        {
            return null;
        }
        IEnumerable<FamilyInstance> candidates = CollectTagged(document, schema)
            .OfType<FamilyInstance>()
            .Where(instance => instance.Symbol.Family.Id == taskFamily);
        return FindTaggedElement(candidates, schema, keySet);
    }

    private static Element? FindTaggedOpening(ExistingTargetQuery query, Schema schema, HashSet<string> keySet)
    {
        IEnumerable<Element> candidates = CollectTagged(query.Document, schema).Where(element => IsOpeningOnHost(element, query));
        return FindTaggedElement(candidates, schema, keySet);
    }

    // Every task and opening that ClashWorks made.
    private static IEnumerable<Element> CollectTagged(Document document, Schema schema)
    {
        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        using var storageFilter = new ExtensibleStorageFilter(schema.GUID);
        using var collector = new FilteredElementCollector(document);
        foreach (Element element in collector.WherePasses(classFilter).WherePasses(storageFilter))
        {
            yield return element;
        }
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

            if (ReadTaskBox(candidate, query.Frame, toOpening, query.IsWall) is not { } existingBox)
            {
                ignored.Add($"{id} ({family}): box unreadable (misaligned or no solid body)");
            }
            // Tasks have no host and overhang it, so those of a wall or slab close by reach into this one.
            // shortcut: a host whose bounding box covers a neighbour's (L-shaped slab) still passes; test its solids then.
            else if (!ClashOpeningSizing.IsCentredInDepth(existingBox, query.Depth)
                || (query.HostBox is { } host && !ClashOpeningSizing.IsCentredOn(existingBox, host)))
            {
                ignored.Add($"{id} ({family}): task of another wall or slab");
            }
            else
            {
                yield return new Candidate(candidate, existingBox);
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

        using var classFilter = new ElementMulticlassFilter([typeof(Opening), typeof(FamilyInstance)]);
        List<string> ignored = [];
        List<string> outOfContext = [];
        foreach (Element candidate in collector.WherePasses(classFilter).WherePasses(bboxFilter))
        {
            if (!IsOpeningOnHost(candidate, query))
            {
                continue;
            }

            long id = ElementIdHelper.GetRaw(candidate.Id);
            string family = candidate is FamilyInstance instance ? instance.Symbol.FamilyName : "Opening";
            if (ReadExistingOpeningBox(candidate, query.Frame, toOpening, query.Depth, query.IsWall) is not { } existingBox)
            {
                string turned = candidate is FamilyInstance unread
                    ? $", turned {ClashGeometryBounds.DescribeDeg(unread.HandOrientation.AngleTo(query.Frame.BasisX))}"
                    : "";
                ignored.Add($"{id} ({family}): box unreadable{turned}");
                continue;
            }

            bool inContext = IsInCurrentContext(candidate);
            if (!inContext)
            {
                string option = candidate.DesignOption?.Name ?? "main";
                outOfContext.Add($"{id} ({family}, designOption={option})");
            }
            // A native opening without our tag was drawn by hand: taking it in would delete someone's work.
            bool ours = candidate is not Opening || ReadStoredPairKeys(candidate).Count > 0;
            yield return new Candidate(candidate, existingBox, Absorbable: ours);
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

    private static bool IsOpeningOnHost(Element element, ExistingTargetQuery query) =>
        element is Opening opening ? opening.Host?.Id == query.Host.Element.Id : ClashOpeningHostedFamily.IsOnHost(element, query);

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
        // An upright task facing along an opening axis stands square to the host. A wall has one such way, a slab two:
        // turned by 90° it opens the same box, and an update turns it back (AlignFacing).
        XYZ facing = task.FacingOrientation;
        bool square = facing.CrossProduct(frame.BasisX).GetLength() <= Tolerance
            || (!isWall && facing.CrossProduct(frame.BasisY).GetLength() <= Tolerance);
        return square && transform.BasisZ.IsAlmostEqualTo(XYZ.BasisZ, Tolerance)
            ? ClashOpeningGeometry.MeasureTask(task, toOpening)
            : null;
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

    private static T? FindTaggedElement<T>(IEnumerable<T> candidates, Schema schema, HashSet<string> pairKeys) where T : Element =>
        candidates.FirstOrDefault(candidate => ReadStoredPairKeys(candidate, schema).Any(pairKeys.Contains));

    public static IReadOnlyList<string> ReadStoredPairKeys(Element element, Schema schema)
    {
        using Entity entity = element.GetEntity(schema);
        return entity.IsValid()
            ? ClashOpeningSizing.ParseStoredPairs(entity.Get<string>(PairField))
            : [];
    }

    /// <summary>The keys of the pairs a task or opening was made for; empty for one that ClashWorks did not make.</summary>
    public static IReadOnlyList<string> ReadStoredPairKeys(Element element)
    {
        using Schema? schema = Schema.Lookup(_schemaId);
        return schema is null ? [] : ReadStoredPairKeys(element, schema);
    }

    /// <summary>The openings ClashWorks already cut in one host, in the opening axes.</summary>
    public static Box3D[] ReadOwnOpenings(Document document, string hostKey, Transform frame, (double Min, double Max) depth, bool isWall)
    {
        using Schema? schema = Schema.Lookup(_schemaId);
        if (schema is null)
        {
            return [];
        }
        using Transform toOpening = frame.Inverse;
        return [.. CollectTagged(document, schema)
            .Where(element => ReadStoredPairKeys(element, schema).Any(key => IsPairOf(key, hostKey)))
            .Select(element => ReadExistingOpeningBox(element, frame, toOpening, depth, isWall))
            .OfType<Box3D>()];
    }

    public static string PairKey(ClashOpeningElement source, ClashOpeningElement host) => source.Key + "\n" + host.Key;

    public static bool IsPairOf(string pairKey, string hostKey) => pairKey.EndsWith("\n" + hostKey, StringComparison.Ordinal);

    /// <summary>Whether the service of a pair can be looked for: it is in the model, or in a link that is loaded now.</summary>
    public static bool IsSourceLinkLoaded(Document document, string pairKey)
    {
        string source = pairKey.Split('\n')[0];
        int slash = source.IndexOf('/');
        return slash < 0 || document.GetElement(source.Substring(0, slash)) is RevitLinkInstance link && link.GetLinkDocument() is not null;
    }

    /// <summary>The pipes, ducts, trays, equipment and link tasks of the model and its loaded links whose bounds reach a box given in the opening axes.</summary>
    public static List<(ClashOpeningElement Source, ClashOpeningServiceKind Kind)> FindServices(Document document, Transform frame, Box3D box)
    {
        List<(ClashOpeningElement Source, ClashOpeningServiceKind Kind)> found = [];
        foreach ((Element element, ClashOpeningServiceKind kind) in CollectServices(document, frame, box))
        {
            found.Add((new ClashOpeningElement(element), kind));
        }
        foreach ((RevitLinkInstance link, Document linked) in LinkHelper.EnumerateLoadedLinks(document))
        {
            using Transform toProject = link.GetTotalTransform();
            using Transform toLink = toProject.Inverse;
            using Transform frameInLink = toLink.Multiply(frame);
            foreach ((Element element, ClashOpeningServiceKind kind) in CollectServices(linked, frameInLink, box))
            {
                found.Add((new ClashOpeningElement(element, link, link.GetTotalTransform()), kind));
            }
        }
        return found;
    }

    private static IEnumerable<(Element Element, ClashOpeningServiceKind Kind)> CollectServices(Document document, Transform frame, Box3D box)
    {
        using Outline outline = ClashOpeningGeometry.BuildSearchOutline(frame, box, 0);
        using var bboxFilter = new BoundingBoxIntersectsFilter(outline);
        using var collector = new FilteredElementCollector(document);
        foreach (Element element in collector.WhereElementIsNotElementType().WherePasses(bboxFilter))
        {
            // A link's task counts in any design option: an opening may have been made for it.
            if (ClashOpeningGeometry.TryGetServiceKind(element, out ClashOpeningServiceKind kind)
                && (kind == ClashOpeningServiceKind.Task || element.DesignOption is { IsPrimary: true } || IsInCurrentContext(element)))
            {
                yield return (element, kind);
            }
        }
    }

    public static Schema GetOrCreateSchema() => Schema.Lookup(_schemaId) ?? CreateSchema();

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = SchemaHelper.CreatePublicSchemaBuilder(_schemaId, SchemaName);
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
        string kind = match.TaggedForClash ? "tagged for this clash"
            : ReadStoredPairKeys(existing).Count > 0 ? "tagged for other clashes"
            : "no tag";
        return $"{ElementIdHelper.GetRaw(existing.Id)} ({family}, {kind}, {box})";
    }
}

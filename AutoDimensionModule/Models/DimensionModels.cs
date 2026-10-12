using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
// Center этапы не читают.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq, XYZ Center);

// Куда линия отодвигается от грани: комната — внутрь, периметр — наружу здания.
// PerpOffset растёт вдоль неё. Совпадение векторов — «в одну сторону», больший PerpOffset — «дальше».
// Rooms пусты — периметр. Первая комната — та, из чьей хорды линия выросла (у склейки линий — рамы).
internal sealed record DimLine(
    XYZ Direction,
    XYZ ShiftNormal,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomRef> Rooms)
{
    // При создании — из частей хорды; дописанные Id меняет WithBoundaryWeight.
    public BoundaryWeight Weight { get; init; }

    // Элемент веса линии и причина веса — для лога. 0 — без хоста (замыкание периметра, часть без Id).
    public long HostId { get; init; }

    public string WeightWhy { get; init; } = string.Empty;

    // BoundId и пробник угла ∪ Outline-полоса. До привязки пусто.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Поперечный зазор до оси стены, целые мм. Нет стены по лучу — int.MaxValue.
    public int WallAxisGapMm { get; init; }

    // Зазор для счёта: среднее двух сторон (по нормали и против), у каждой — минимум до грани стены, не больше MissingFaceGapMm. Ставится вместе с WallAxisGapMm.
    internal int ScoreGapMm { get; init; }

    // Среднее до своих параллельных стен, целые мм. null — своих параллельных нет (коэффициент o = 0,5). Пишет WithOwnWallMean.
    internal int? OwnWallMeanMm { get; init; }

    // Только периметр: отступ и склейка 09/10. null — ось параллельной стены ещё не искали. Пусто — стены нет, отступ не запрещён.
    internal IReadOnlyList<double>? WallAxes { get; init; }

    // Номер в логе прогона. Склейка в помещение получает новый; родителей помнит DimLineJournal.
    public int TraceId { get; init; }

    // Шаг 13: число общих граней и TraceId партнёров; в логе dup=N #партнёры.
    internal int DuplicateFaces { get; init; }

    internal IReadOnlyList<int> DuplicateWith { get; init; } = [];

    // Последний счёт одной линии (DimLineScore; счёт пары DimPairScore сюда не пишется): проход пар в помещении 07, склейка 09 и 10, дотягивание 11, выбор победителя 12 после забранных Id. null — ещё не считали. В логе score=.
    internal DimLineScore? Score { get; init; }

    // Мировые проекции граней на Direction, по возрастанию; обновляются вместе со счётом.
    internal IReadOnlyList<double> ReferenceAlongFt { get; init; } = [];

    // Исход сравнения встречных нормалей при склейке: loser:gap<=winner:gap. В логе oppose=.
    internal string? Oppose { get; init; }

    // Коэффициент веса в счёте: у склейки — среднее родителей. null — коэффициент Weight.
    internal double? WeightShare { get; init; }

    internal double Length => AlongMax - AlongMin;

    // Нет помещений — null. Иначе среднее IsoperimetricAreaFtSq.
    internal double? MeanIsoperimetricAreaFtSq()
        => Rooms.Count == 0 ? null : Rooms.Average(static room => room.IsoperimetricAreaFtSq);

    internal bool IsPerimeter => Rooms.Count == 0;

    // Finish-хорды комнат, из которых линия выросла: по их концам Attach ищет углы. У периметра пусто.
    internal IReadOnlyList<Line> Chords { get; init; } = [];

    // Id частей хорды. Их вес уже в Weight (проём знает только сбор), WithBoundaryWeight их не переразрешает.
    internal IReadOnlyList<ElementId> OwnBoundaryElementIds { get; init; } = [];

    // Победитель малого помещения (07): размер идёт только между перпендикулярными стенами. Параллельная стена
    // в размер приносит торцы у проёмов, поэтому Attach после угла и пробы снимает её Id снова (WithPerpendicularWallsOnly).
    internal bool PerpendicularOnly { get; init; }

    // Id, снятые у PerpendicularOnly-линии. Запасной вариант размещения: меньше двух граней — размер строится и по ним.
    internal IReadOnlyList<long> StrippedIds { get; init; } = [];

    // Принятый Id → причина для лога размера (`reach`, `corner`, `contour`, `probe`, `opposite`; пусто — «?»).
    // Не свои: цели дотягивания, Id выбора победителя, пробник угла; у периметра — все. Порядок — порядок приёма.
    internal IReadOnlyDictionary<long, string> Adopted { get; init; } = _emptyAdopted;

    private static readonly IReadOnlyDictionary<long, string> _emptyAdopted = new Dictionary<long, string>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. OwnBoundaryElementIds
            .Concat(Adopted.Keys.Select(ElementIdHelper.Create))
            .Where(static id => id != ElementId.InvalidElementId)];

    // Свои Id не переразрешаются. Комната начинает со своего веса, периметр — только с Id.
    // Grid нужен размеру, но веса не имеет и хостом веса не становится.
    // При равенстве остаётся прежний HostId, иначе меньший Id.
    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>(OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw));
        bool chosen = !IsPerimeter;
        BoundaryWeight best = Weight;
        long host = chosen ? HostId : 0;
        string why = chosen ? WeightWhy : string.Empty;
        foreach (long raw in Adopted.Keys)
        {
            if (!known.Add(raw))
            {
                continue;
            }

            Element? element = view.Document.GetElement(ElementIdHelper.Create(raw));
            if (element is Grid)
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWithWhy(element, view);
            BoundaryWeight combined = chosen ? best.Combine(weight) : weight;
            if (!chosen || combined != best
                || (weight == best && (host == 0 || raw == HostId || (host != HostId && raw < host))))
            {
                chosen = true;
                best = combined;
                host = raw;
                why = reason;
            }
        }

        return !chosen || (Weight == best && HostId == host && WeightWhy == why)
            ? this
            : this with { Weight = best, HostId = host, WeightWhy = why };
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    // Скалярное произведение < 0. Ноль и совпадение — не пара.
    internal bool ShiftOpposes(DimLine other) => ShiftNormal.DotProduct(other.ShiftNormal) < 0;

    // Один раз. Дальше отступ периметра и склейка 09/10 читают числа, список стен не обходят.
    internal DimLine WithWallAxis(IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        if (WallAxes is not null)
        {
            return this;
        }

        double? axis = RoomHoleGridReach.NearestParallelAxisPerp(Span, walls);
        return this with { WallAxes = axis is double value ? [value] : [] };
    }

    // Шаги 04–12 переставляются, до сдвига WallAxisGapMm = 0: склейка и выбор победителя меряют зазор заново.
    internal DimLine WithWallAxisGap(IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => this with
        {
            WallAxisGapMm = RoomHoleGridReach.AxisGapMm(Span, walls),
            ScoreGapMm = RoomHoleGridReach.FaceGapMm(Span, walls),
        };

    // Свои стены — по BoundaryElementId из own (HostId). Счёт o. null в OwnWallMeanMm — параллельных нет.
    internal DimLine WithOwnWallMean(ILookup<long, RoomHoleGridReach.Axis> own)
    {
        return this with
        {
            OwnWallMeanMm = RoomHoleGridReach.MeanOwnWallMm(Span, BoundaryElementIds.SelectMany(id => own[ElementIdHelper.GetRaw(id)])),
        };
    }

    // Остаются свои и принятые Id, для которых keep истинно; снятые пишутся в StrippedIds. Вес и HostId не пересчитываются (вес липкий).
    internal DimLine KeepBoundaryIds(Func<long, bool> keep)
    {
        ElementId[] ownKept = [.. OwnBoundaryElementIds.Where(id => keep(ElementIdHelper.GetRaw(id)))];
        var adopted = Adopted.Where(pair => keep(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
        if (ownKept.Length == OwnBoundaryElementIds.Count && adopted.Count == Adopted.Count)
        {
            return this;
        }

        // Снятые Id остаются в StrippedIds: размер без них может не набрать двух граней.
        long[] removed = [.. OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw).Concat(Adopted.Keys).Where(raw => !keep(raw))];
        return this with { OwnBoundaryElementIds = ownKept, Adopted = adopted, StrippedIds = [.. StrippedIds.Union(removed)] };
    }

    // axesOf — оси стены по Id (у Г-образной их несколько); тот же допуск, что у шага 07: хватает одной перпендикулярной.
    // Параллельная и косая стена снимаются, снятые Id пишутся в StrippedIds. Нет осей (колонна, дуга,
    // элемент не из снимка вида) — Id остаётся.
    internal DimLine WithPerpendicularWallsOnly(Func<long, XYZ[]> axesOf)
        => KeepBoundaryIds(raw => IsPerpendicularOrAxisless(axesOf(raw)));

    // PerpendicularOnly-линия по осям стен вида (own): то же снятие, что в Attach. Обычная линия — без изменений.
    internal DimLine WithoutParallelWalls(ILookup<long, RoomHoleGridReach.Axis> own)
        => PerpendicularOnly ? WithPerpendicularWallsOnly(raw => StraightAxes(own[raw])) : this;

    private bool IsPerpendicularOrAxisless(XYZ[] axes)
        => axes.Length == 0 || axes.Any(axis => SegmentMergePredicate.ArePerpendicular(Direction, axis));

    // Дуга тесселируется в непараллельные оси: как в Attach (там у дуги нет LocationCurve-линии), оси у неё нет, Id остаётся.
    private static XYZ[] StraightAxes(IEnumerable<RoomHoleGridReach.Axis> axes)
    {
        XYZ[] directions = [.. axes.Select(static axis => axis.Direction)];
        return directions.All(direction => VectorHelper.IsParallel(directions[0], direction)) ? directions : [];
    }

    // Свои и уже принятые Id не дописываются.
    internal DimLine WithAdopted(IEnumerable<ElementId> ids, string why)
    {
        HashSet<ElementId> known = BoundaryElementIds;
        Dictionary<long, string>? adopted = null;
        foreach (ElementId id in ids)
        {
            if (Accepts(id) && known.Add(id))
            {
                adopted ??= Adopted.ToDictionary(static pair => pair.Key, static pair => pair.Value);
                adopted[ElementIdHelper.GetRaw(id)] = why;
            }
        }

        return adopted is null ? this : this with { Adopted = adopted };
    }

    // Склейка в помещение: принятые обеих, первая подпись побеждает. Свидетели (привязки периметра, дотягивание)
    // переживают склейку как принятые без причины: Attach комнат читает их отсюда.
    internal static Dictionary<long, string> UnionAdopted(IReadOnlyList<DimLine> lines)
    {
        var adopted = new Dictionary<long, string>();

        IEnumerable<KeyValuePair<long, string>> witnesses = UnionDimensionElementIds(lines).Select(static raw => new KeyValuePair<long, string>(raw, string.Empty));

        foreach (KeyValuePair<long, string> pair in lines.SelectMany(static line => line.Adopted).Concat(witnesses))
        {
            if (pair.Key > 0 && !adopted.ContainsKey(pair.Key))
            {
                adopted.Add(pair.Key, pair.Value);
            }
        }

        return adopted;
    }

    private static bool Accepts(ElementId id) => ElementIdHelper.GetRaw(id) > 0;

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    // alongMm — грани, которые уйдут в NewDimension: положение вдоль линии. Площадь и центр — средние по помещениям.
    // collisionCount — стены и колонны, которые режет линия.
    internal DimLine WithScore(IReadOnlyList<double> alongMm, int collisionCount)
    {
        var score = DimLineScore.Of(
            WeightShare ?? DimLineScore.WeightShare(Weight),
            ScoreGapMm,
            MeanIsoperimetricAreaFtSq(),
            Rooms.Count == 0 ? 0 : Rooms.Average(room => DimLineScore.CenterShare(CenterGapMm(room.Center))),
            DimensionReferenceDensity.Measure(alongMm),
            UnitManager.FootToWholeMm(Length),
            OwnWallMeanMm) with { CollisionCount = collisionCount };
        return this with { Score = score };
    }

    // Шаги 07, 11 и 12: следующий этап читает уже эту линию. Склейка сюда не входит.
    // В счёте вес — доля склейки, если она задана, иначе вес по текущим Id. Оба зазора и свои стены — по оси.
    // Ось стены склейки пишет Measured: здесь WallAxes не сбрасывается.
    internal DimLine WithFresh(
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own)
    {
        // Параллельную стену, принятую после шага 07, снимаем до счёта: он видит те же Id, что дойдут до размера.
        DimLine clean = WithoutParallelWalls(own);
        return references.Scored(clean.WithBoundaryWeight(view).WithWallAxisGap(walls).WithOwnWallMean(own));
    }

    // Без повторов по Id. Первое вхождение остаётся: у склейки — рама, у победителя — его прежний список.
    internal static List<RoomRef> UnionRooms(DimLine left, DimLine right)
    {
        var seen = new HashSet<long>();
        var rooms = new List<RoomRef>();
        Add(left);
        Add(right);
        return rooms;

        void Add(DimLine line)
        {
            foreach (RoomRef room in line.Rooms)
            {
                if (seen.Add(ElementIdHelper.GetRaw(room.Id)))
                {
                    rooms.Add(room);
                }
            }
        }
    }

    // Поперёк оси, перпендикуляр к её продолжению: |центр·нормаль − PerpOffset|.
    private double CenterGapMm(XYZ center) => UnitManager.FootToWholeMm(Math.Abs(center.DotProduct(ShiftNormal) - PerpOffset));

    // Чертёж и размер у комнат и периметра — из оси.
    internal Line? TryToLine(double cutZ)
    {
        double span = Length;
        return span < DimensionThresholds.ShortCurveTolerance ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset, cutZ);
    }
}

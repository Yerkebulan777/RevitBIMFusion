using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Грань опоры линии: хост и центр из кеша геометрии (PlanLineDimensioner.GeometryCache); double сравниваются точно.
internal readonly record struct FaceKey(long HostId, double X, double Y, double Z);

// Снимок без сырой S: offset/фильтр читают IsoperimetricAreaFtSq, шаг 07 — ещё непрямоугольность.
// Center этапы не читают.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq, XYZ Center)
{
    public double ShapeComplexity { get; init; }
}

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

    // Зазор для счёта: средняя глубина вперёд до грани стены, взвешенная по длине перекрытия, с пределом MeanGapCapMm; нет стены — int.MaxValue (g = 1). Ставится вместе с WallAxisGapMm.
    internal int ScoreGapMm { get; init; }

    // Только периметр: отступ и склейка 11. null — ось параллельной стены ещё не искали. Пусто — стены нет, отступ не запрещён.
    internal IReadOnlyList<double>? WallAxes { get; init; }

    // Номер в логе прогона. Склейка в помещение получает новый; родителей помнит DimLineJournal.
    public int TraceId { get; init; }

    // Шаг 12: число общих граней и TraceId партнёров; в логе dup=N #партнёры.
    internal int DuplicateFaces { get; init; }

    internal int ReferenceFaceCount { get; init; }

    internal IReadOnlyList<int> DuplicateWith { get; init; } = [];

    // Stable references шага 12: грани пересекаемых элементов, которые ledger не отдаёт.
    internal IReadOnlyList<string> CrossingFaceReferences { get; init; } = [];
    internal IReadOnlyList<string> CornerFaceReferences { get; init; } = [];

    internal bool AllFacesDuplicated => DuplicateFaces > 0 && DuplicateFaces == ReferenceFaceCount;

    // Последний счёт одной линии (DimLineScore; счёт пары DimPairScore сюда не пишется): проход пар в помещении 10, склейка 11, дотягивание 09. null — ещё не считали. В логе score=.
    internal DimLineScore? Score { get; init; }

    // Мировые проекции граней на Direction, по возрастанию; обновляются вместе со счётом.
    internal IReadOnlyList<double> ReferenceAlongFt { get; init; } = [];

    // Те же грани ключами, без повторов и без Grid: грани, повторяющиеся у других линий, склейка 11 учитывает в u. Обновляются вместе со счётом.
    internal IReadOnlyList<FaceKey> ReferenceFaces { get; init; } = [];

    // Прогноз текста склейки 11 (рамки по рядам + полоса средней глубины) — только при отладке 16 Analysis, рисуется там.
    internal IReadOnlyList<Services.TextLayout.LabelQuad> TextForecast { get; init; } = [];

    // Исход сравнения встречных нормалей при склейке: loser:gap<=winner:gap. В логе oppose=.
    internal string? Oppose { get; init; }

    // Причина сдвига 07: "(база500+зазор150+форма100)"; пишется в строке рядом с Δperp. Пусто — 07 не сдвигал.
    internal string OffsetWhy { get; init; } = string.Empty;

    internal double Length => AlongMax - AlongMin;

    internal bool MeetsMinimumLength => Weight != BoundaryWeight.Invisible
        && UnitManager.FootToWholeMm(Length) >= Weight.MinLengthMm(DimLineLogText.IsCardinal(Direction));

    // Нет помещений — null. Иначе среднее IsoperimetricAreaFtSq.
    internal double? MeanIsoperimetricAreaFtSq()
        => Rooms.Count == 0 ? null : Rooms.Average(static room => room.IsoperimetricAreaFtSq);

    internal bool IsPerimeter => Rooms.Count == 0;

    // Помещения, в которые вошёл хвост дотяга (09). Только для счёта a и c: шаги, сдвиг и раскладка читают Rooms.
    internal IReadOnlyList<RoomRef> EnteredRooms { get; init; } = [];

    // Finish-хорды комнат, из которых линия выросла: по их концам Attach ищет углы. У периметра пусто.
    internal IReadOnlyList<Line> Chords { get; init; } = [];

    // Id частей хорды. Их вес уже в Weight (проём знает только сбор), WithBoundaryWeight их не переразрешает.
    internal IReadOnlyList<ElementId> OwnBoundaryElementIds { get; init; } = [];

    // Победитель малого помещения (10): размер идёт только между перпендикулярными стенами. Параллельная стена
    // в размер приносит торцы у проёмов, поэтому Attach после угла и пробы снимает её Id снова (WithPerpendicularWallsOnly).
    internal bool PerpendicularOnly { get; init; }

    // Id, снятые у PerpendicularOnly-линии. Запасной вариант размещения: меньше двух граней — размер строится и по ним.
    internal IReadOnlyList<long> StrippedIds { get; init; } = [];

    // Принятый Id → причина для лога размера (`reach`, `corner`, `contour`, `probe`, `opposite`; пусто — «?»).
    // Не свои: цели дотягивания, Id прохода пар 10, пробник угла; у периметра — все. Порядок — порядок приёма.
    internal IReadOnlyDictionary<long, string> Adopted { get; init; } = _emptyAdopted;

    private static readonly IReadOnlyDictionary<long, string> _emptyAdopted = new Dictionary<long, string>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. OwnBoundaryElementIds
            .Concat(Adopted.Keys.Select(ElementIdHelper.Create))
            .Where(static id => id != ElementId.InvalidElementId)];

    // Свои и принятые Id сырыми long. Читает запас текста: свои стены склейки
    // исключаются из запасной границы (мягкий f); жёсткие правила стен это
    // исключение не читают и видят полные стены.
    internal HashSet<long> BoundaryRawIds
        => [.. OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw), .. Adopted.Keys];

    // Свои Id не переразрешаются. Комната начинает со своего веса, периметр — только с Id.
    // Grid нужен размеру, но веса не имеет и хостом веса не становится.
    // При равенстве остаётся прежний HostId, иначе меньший Id.
    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>(OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw));
        BoundaryWeightSelection? selection = IsPerimeter ? null : new(Weight, HostId, WeightWhy);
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
            var candidate = new BoundaryWeightSelection(weight, raw, reason);
            selection = BoundaryWeightSelection.Choose(selection, candidate, HostId);
        }

        return selection is not { } selected || (Weight == selected.Weight && HostId == selected.HostId && WeightWhy == selected.Why)
            ? this
            : this with { Weight = selected.Weight, HostId = selected.HostId, WeightWhy = selected.Why };
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    // Скалярное произведение < 0. Ноль и совпадение — не пара.
    internal bool ShiftOpposes(DimLine other) => ShiftNormal.DotProduct(other.ShiftNormal) < 0;

    // Просвет между стенами поперёк линии, мм: WallAxisGapMm вперёд плюс тот же замер назад (нужен WithWallAxisGap).
    // Стены с одной из сторон нет — 0.
    internal double TransverseSpanMm(IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        int backMm = PlanWallAxes.AxisGapMm(Span.Reversed, walls);
        return WallAxisGapMm == int.MaxValue || backMm == int.MaxValue ? 0 : (double)WallAxisGapMm + backMm;
    }

    // Один раз. Дальше отступ периметра и склейка 11 читают числа, список стен не обходят.
    internal DimLine WithWallAxis(IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        if (WallAxes is not null)
        {
            return this;
        }

        double? axis = PlanWallAxes.NearestParallelAxisPerp(Span, walls);
        return this with { WallAxes = axis is double value ? [value] : [] };
    }

    // Шаги комнаты переставляются, до сдвига WallAxisGapMm = 0: склейка и проход пар меряют зазор заново.
    internal DimLine WithWallAxisGap(IReadOnlyList<PlanWallAxes.Axis> walls)
        => this with
        {
            WallAxisGapMm = PlanWallAxes.AxisGapMm(Span, walls),
            ScoreGapMm = PlanWallAxes.FaceGapMm(Span, walls),
        };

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

    // axesOf — оси стены по Id (у Г-образной их несколько); тот же допуск, что у шага 10: хватает одной перпендикулярной.
    // Параллельная и косая стена снимаются, снятые Id пишутся в StrippedIds. Нет осей (колонна, дуга,
    // элемент не из снимка вида) — Id остаётся.
    internal DimLine WithPerpendicularWallsOnly(Func<long, XYZ[]> axesOf)
        => KeepBoundaryIds(raw => IsPerpendicularOrAxisless(axesOf(raw)));

    // PerpendicularOnly-линия по осям стен вида (own): то же снятие, что в Attach. Обычная линия — без изменений.
    internal DimLine WithoutParallelWalls(ILookup<long, PlanWallAxes.Axis> own)
        => PerpendicularOnly ? WithPerpendicularWallsOnly(raw => StraightAxes(own[raw])) : this;

    private bool IsPerpendicularOrAxisless(XYZ[] axes)
        => axes.Length == 0 || axes.Any(axis => SegmentMergePredicate.ArePerpendicular(Direction, axis));

    // Дуга тесселируется в непараллельные оси: как в Attach (там у дуги нет LocationCurve-линии), оси у неё нет, Id остаётся.
    private static XYZ[] StraightAxes(IEnumerable<PlanWallAxes.Axis> axes)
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

    // alongMm — грани, которые уйдут в NewDimension: положение вдоль линии. Площадь и центр — средние по Rooms и EnteredRooms.
    // collisionCount — стены и колонны, которые режет линия.
    internal DimLine WithScore(IReadOnlyList<double> alongMm, int collisionCount)
    {
        IReadOnlyList<RoomRef> scored = EnteredRooms.Count == 0 ? Rooms : DistinctRooms(Rooms.Concat(EnteredRooms));
        var score = DimLineScore.Of(
            ScoreGapMm,
            scored.Count == 0 ? null : scored.Average(static room => room.IsoperimetricAreaFtSq),
            scored.Count == 0 ? DimLineScore.Neutral : scored.Average(room => DimLineScore.CenterShare(CenterGapMm(room.Center))),
            DimensionReferenceDensity.Measure(alongMm)) with { CollisionCount = collisionCount };
        return this with { Score = score };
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

    internal static List<RoomRef> UnionEnteredRooms(DimLine left, DimLine right)
        => DistinctRooms(left.EnteredRooms.Concat(right.EnteredRooms));

    // Приоритет у нормали сдвига вверх (+Y) или влево (−X). У наклонной — разность Y − X.
    // > 0 — sibling предпочтительнее line, < 0 — line, 0 — нормали в одну сторону.
    internal static int CompareShiftDirection(DimLine line, DimLine sibling)
        => CompareShiftDirection(line.ShiftNormal, sibling.ShiftNormal);

    internal static int CompareShiftDirection(XYZ line, XYZ sibling)
    {
        double difference = (sibling.Y - sibling.X) - (line.Y - line.X);
        return Math.Abs(difference) < SegmentMergePredicate.AlmostEqualTolerance ? 0 : Math.Sign(difference);
    }

    // Общая развязка ничьей счёта (08, 10, 11): нормаль вверх/влево, затем меньший TraceId (раньше создана). > 0 — sibling побеждает.
    internal static int CompareTieBreak(DimLine line, DimLine sibling)
    {
        int byDirection = CompareShiftDirection(line, sibling);
        return byDirection != 0 ? byDirection : line.TraceId.CompareTo(sibling.TraceId);
    }

    // Без повторов по Id, первое вхождение остаётся.
    private static List<RoomRef> DistinctRooms(IEnumerable<RoomRef> rooms)
    {
        var seen = new HashSet<long>();
        return [.. rooms.Where(room => seen.Add(ElementIdHelper.GetRaw(room.Id)))];
    }

    // Поперёк оси, перпендикуляр к её продолжению: |центр·нормаль − PerpOffset|.
    private double CenterGapMm(XYZ center) => UnitManager.FootToWholeMm(Math.Abs(center.DotProduct(ShiftNormal) - PerpOffset));

    // Чертёж и размер у комнат и периметра — из оси.
    // minLength — Application.ShortCurveTolerance (Line.CreateBound).
    internal Line? TryToLine(double cutZ, double minLength)
    {
        double span = Length;
        return span < minLength ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset, cutZ);
    }
}

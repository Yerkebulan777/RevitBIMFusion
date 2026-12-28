namespace ClashWorksModule.Core;

/// <summary>What a refusal does to the clash.</summary>
internal enum ClashOpeningRefusalKind
{
    /// <summary>Nothing is made: the clash needs no opening, or it is left to be made by hand.</summary>
    NotMade,

    /// <summary>The rules forbid an opening here: the clash goes to «Активн.» without a press.</summary>
    Forbidden,

    /// <summary>The elements no longer meet, so the clash is solved.</summary>
    NoIntersection,
}

/// <summary>Why a clash, or the plan for it, gets no opening or task.</summary>
internal sealed record ClashOpeningRefusal(string Message, ClashOpeningRefusalKind Kind = ClashOpeningRefusalKind.NotMade)
{
    /// <summary>The elements no longer meet: the clash counts as solved, whatever the report says.</summary>
    public static ClashOpeningRefusal NoIntersection { get; } = new("Элементы не пересекаются.", ClashOpeningRefusalKind.NoIntersection);

    /// <summary>The rules forbid an opening for this clash: it goes to «Активн.».</summary>
    public bool Forbidden => Kind == ClashOpeningRefusalKind.Forbidden;
}

/// <summary>
/// One clash as it was measured, in the opening axes: X and Y lie in the opening plane, Z runs through the host, whose
/// faces are <see cref="HostDepth"/>. <see cref="IsRun"/> is a straight run (MEPCurve), not a fitting. A service's
/// directions are read on a floor only, where they can matter, and <see cref="IsBox"/> for a link's task only.
/// </summary>
internal readonly record struct ClashOpeningFacts(
    ClashOpeningServiceKind Kind,
    Box3D Body,
    (double Min, double Max) HostDepth,
    bool IsRun,
    bool HostIsFloor = false,
    double[]? ServiceAxesZ = null,
    bool IsBox = true);

/// <summary>A straight piece of the host's outer contour, in the opening plane.</summary>
internal readonly record struct ClashPlanEdge((double X, double Y) From, (double X, double Y) To);

/// <summary>
/// The plan as the rules read it: its clashes, the box it asks for, and whether it places anything new.
/// <see cref="MeasureHostSides"/> gives a contour per host side; it is called only where an edge margin applies.
/// </summary>
internal sealed record ClashOpeningPlanFacts(
    ClashOpeningMode Mode,
    IReadOnlyList<ClashOpeningFacts> Clashes,
    Box3D Sized,
    bool PlacesNew,
    bool HostIsWall,
    Func<IReadOnlyList<IReadOnlyList<ClashPlanEdge>>> MeasureHostSides);

/// <summary>
/// The refusals of the opening rules («Правила коротко» in the guide), read in one fixed order over measured facts. Revit
/// measures and this decides, so the preview, the press and the auto-fix refuse a clash for the same reason.
/// </summary>
internal static class ClashOpeningRules
{
    /// <summary>
    /// Rule 9, then a link's element that is no box or does not reach into the host, then the clash diagonal, the last only for what would
    /// take an opening: a tray (rule 10) and what stops short keep the refusal the plan names for them.
    /// </summary>
    public static ClashOpeningRefusal? RefuseClash(ClashOpeningFacts clash, ClashOpeningSettings settings, double feetPerMm)
    {
        if (LiesAlongSlab(clash.Kind, clash.HostIsFloor, clash.ServiceAxesZ))
        {
            return new ClashOpeningRefusal("Труба или воздуховод вдоль перекрытия: отверстие запрещено.", ClashOpeningRefusalKind.Forbidden);
        }

        // The category alone does not make a task: a link holds other generic models too.
        if (clash.Kind == ClashOpeningServiceKind.Task && !clash.IsBox)
        {
            return new ClashOpeningRefusal("Элемент связи не похож на задание: нужен один параллелепипед вдоль осей проёма.");
        }

        bool takesOpening = ClashOpeningDecision.TakesOpening(clash.Kind);
        bool stopsShort = ClashOpeningDecision.StopsShort(clash.Kind, clash.IsRun, clash.Body, clash.HostDepth, feetPerMm);
        // Judged here, not with the plan, which forbids what stops short and skips a task that already stands.
        // The link can still be corrected, so the clash is not closed as «Активн.».
        if (clash.Kind == ClashOpeningServiceKind.Task && stopsShort)
        {
            return new ClashOpeningRefusal("Задание не заходит в конструкцию. Исправьте его в связи.");
        }
        bool tooLong = ClashOpeningSizing.ExceedsDiagonal(clash.Body, settings.MaxOpeningDiagonalMm, feetPerMm);
        return takesOpening && !stopsShort && tooLong
            ? new ClashOpeningRefusal($"Диагональ коллизии превышает {settings.MaxOpeningDiagonalMm} мм.")
            : null;
    }

    /// <summary>
    /// What is already in place cuts nothing new, so neither its category nor its size is judged. Otherwise rule 10 comes
    /// first, then what stops short, then the diagonal of the opening and its distance to the host edges.
    /// </summary>
    public static ClashOpeningRefusal? RefusePlan(ClashOpeningPlanFacts plan, ClashOpeningSettings settings, double feetPerMm)
    {
        if (!plan.PlacesNew)
        {
            return null;
        }
        if (plan.Clashes.Any(clash => !ClashOpeningDecision.TakesOpening(clash.Kind)))
        {
            return new ClashOpeningRefusal("Отверстия только для ВК, ОВ, оборудования и заданий из связи.", ClashOpeningRefusalKind.Forbidden);
        }
        if (plan.Clashes.Any(clash => ClashOpeningDecision.StopsShort(clash.Kind, clash.IsRun, clash.Body, clash.HostDepth, feetPerMm)))
        {
            return new ClashOpeningRefusal("Элемент не проходит конструкцию насквозь: отверстие запрещено.", ClashOpeningRefusalKind.Forbidden);
        }
        string noun = plan.Mode == ClashOpeningMode.Opening ? "отверстия" : "задания";
        if (ClashOpeningSizing.ExceedsDiagonal(plan.Sized, settings.MaxOpeningDiagonalMm, feetPerMm))
        {
            return new ClashOpeningRefusal($"Диагональ {noun} превышает {settings.MaxOpeningDiagonalMm} мм. Сделайте вручную.");
        }
        if (ClashOpeningSizing.Diagonal(plan.Sized) < settings.MinOpeningDiagonalMm * feetPerMm - ClashOpeningSizing.Tolerance)
        {
            return new ClashOpeningRefusal($"Диагональ {noun} меньше {settings.MinOpeningDiagonalMm} мм. Сделайте вручную.");
        }

        double marginMm = settings.GetEdgeMarginMm(plan.HostIsWall);
        bool tooClose = marginMm > 0 && !plan.MeasureHostSides().All(side => KeepsFromEdges(plan.Sized, side, marginMm * feetPerMm, plan.HostIsWall));
        return tooClose
            ? new ClashOpeningRefusal($"До края конструкции меньше {marginMm} мм. Сделайте вручную.")
            : null;
    }

    /// <summary>
    /// Whether the opening stands inside one side's contour, at least the margin away from its edges; standing exactly
    /// at it is allowed. A wall keeps the margin sideways from its ends only; its top and bottom are not judged.
    /// </summary>
    public static bool KeepsFromEdges(Box3D opening, IReadOnlyList<ClashPlanEdge> edges, double margin, bool isWall)
    {
        List<ClashPlanEdge> outline = WithoutSeams(edges);

        // Grown a tolerance short of the margin, so an edge standing exactly at it stays outside despite float noise.
        Box3D around = ClashOpeningSizing.ExpandWithClearance(opening, margin - ClashOpeningSizing.Tolerance, opening.MinZ, opening.MaxZ);
        // A wall's margin runs sideways, along the height the opening itself takes.
        Box3D sideways = around with { MinY = opening.MinY + ClashOpeningSizing.Tolerance, MaxY = opening.MaxY - ClashOpeningSizing.Tolerance };
        Box3D zone = isWall ? sideways : around;
        bool entered = outline.Any(edge =>
        {
            // An end of a wall is steeper than 45 degrees; its top, bottom and gable slopes are not.
            bool isEnd = Math.Abs(edge.To.Y - edge.From.Y) > Math.Abs(edge.To.X - edge.From.X);

            // A segment enters the zone when its own box overlaps it and its line cuts it.
            return (!isWall || isEnd)
                && Math.Max(edge.From.X, edge.To.X) > zone.MinX && Math.Min(edge.From.X, edge.To.X) < zone.MaxX
                && Math.Max(edge.From.Y, edge.To.Y) > zone.MinY && Math.Min(edge.From.Y, edge.To.Y) < zone.MaxY
                && ClashOpeningDecision.LineCrosses(zone, edge.From, edge.To);
        });
        if (entered)
        {
            return false;
        }

        // With no edge inside, the opening is wholly in or wholly out. From inside, a ray from its centre crosses an odd
        // number of edges. PlanarMath needs an ordered XYZ polygon; these are loose segments without the Revit API.
        double x = (opening.MinX + opening.MaxX) / 2;
        // Just above the centre, which often stands level with a vertex: vertices that meet there need not match to the last bit.
        double y = ((opening.MinY + opening.MaxY) / 2) + (2 * ClashOpeningSizing.Tolerance);
        if (isWall && outline.Count > 0)
        {
            // Past the top or the bottom of a wall, the ray is taken at the nearest height the wall has.
            double bottom = outline.Min(edge => Math.Min(edge.From.Y, edge.To.Y));
            double top = outline.Max(edge => Math.Max(edge.From.Y, edge.To.Y));
            y = Math.Max(bottom + (2 * ClashOpeningSizing.Tolerance), Math.Min(y, top - (2 * ClashOpeningSizing.Tolerance)));
        }
        return outline.Count(edge => (edge.From.Y > y) != (edge.To.Y > y)
            && x < edge.From.X + ((edge.To.X - edge.From.X) * (y - edge.From.Y) / (edge.To.Y - edge.From.Y))) % 2 == 1;
    }

    // A join can split a side into parts. Where two of them run along each other is a seam, not an edge of the host.
    private static List<ClashPlanEdge> WithoutSeams(IReadOnlyList<ClashPlanEdge> edges)
    {
        const double tolerance = ClashOpeningSizing.Tolerance;
        List<ClashPlanEdge> kept = [];
        for (int i = 0; i < edges.Count; i++)
        {
            ClashPlanEdge edge = edges[i];
            double dx = edge.To.X - edge.From.X;
            double dy = edge.To.Y - edge.From.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length <= tolerance)
            {
                continue;
            }

            // The stretches of this edge that other edges cover, as distances from its start.
            List<(double From, double To)> covered = [];
            for (int j = 0; j < edges.Count; j++)
            {
                (double Along, double Aside) from = Read(edges[j].From);
                (double Along, double Aside) to = Read(edges[j].To);
                if (j != i && Math.Abs(from.Aside) <= tolerance && Math.Abs(to.Aside) <= tolerance)
                {
                    covered.Add((Math.Min(from.Along, to.Along), Math.Max(from.Along, to.Along)));
                }
            }

            double free = 0;
            foreach ((double from, double to) in covered.OrderBy(stretch => stretch.From))
            {
                Keep(free, Math.Min(from, length));
                free = Math.Max(free, to);
            }
            Keep(free, length);

            (double Along, double Aside) Read((double X, double Y) point)
            {
                double px = point.X - edge.From.X;
                double py = point.Y - edge.From.Y;
                return (((px * dx) + (py * dy)) / length, ((py * dx) - (px * dy)) / length);
            }

            (double X, double Y) At(double along) => (edge.From.X + (dx * along / length), edge.From.Y + (dy * along / length));

            void Keep(double from, double to)
            {
                if (to - from > tolerance)
                {
                    kept.Add(new ClashPlanEdge(At(from), At(to)));
                }
            }
        }
        return kept;
    }

    /// <summary>Rule 9: a pipe or duct lying along a level slab would need a slot the length of its run. Every direction is level.</summary>
    public static bool LiesAlongSlab(ClashOpeningServiceKind kind, bool hostIsFloor, double[]? serviceAxesZ) =>
        CanLieAlongSlab(kind, hostIsFloor) && serviceAxesZ is not null && ClashOpeningDecision.RunsAlongSlab(serviceAxesZ);

    /// <summary>Whether rule 9 applies at all, so the directions of the service are worth reading.</summary>
    public static bool CanLieAlongSlab(ClashOpeningServiceKind kind, bool hostIsFloor) =>
        hostIsFloor && kind is (ClashOpeningServiceKind.Pipe or ClashOpeningServiceKind.Duct);
}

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

/// <summary>The plan as the rules read it: its clashes, the box it asks for, and whether it places anything new.</summary>
internal sealed record ClashOpeningPlanFacts(ClashOpeningMode Mode, IReadOnlyList<ClashOpeningFacts> Clashes, Box3D Sized, bool PlacesNew);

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
    /// first, then what stops short, then the diagonal of the opening.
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
        if (!ClashOpeningSizing.ExceedsDiagonal(plan.Sized, settings.MaxOpeningDiagonalMm, feetPerMm))
        {
            return null;
        }

        string noun = plan.Mode == ClashOpeningMode.Opening ? "отверстия" : "задания";
        return new ClashOpeningRefusal($"Диагональ {noun} превышает {settings.MaxOpeningDiagonalMm} мм. Сделайте вручную.");
    }

    /// <summary>Rule 9: a pipe or duct lying along a level slab would need a slot the length of its run. Every direction is level.</summary>
    public static bool LiesAlongSlab(ClashOpeningServiceKind kind, bool hostIsFloor, double[]? serviceAxesZ) =>
        CanLieAlongSlab(kind, hostIsFloor) && serviceAxesZ is not null && ClashOpeningDecision.RunsAlongSlab(serviceAxesZ);

    /// <summary>Whether rule 9 applies at all, so the directions of the service are worth reading.</summary>
    public static bool CanLieAlongSlab(ClashOpeningServiceKind kind, bool hostIsFloor) =>
        hostIsFloor && kind is (ClashOpeningServiceKind.Pipe or ClashOpeningServiceKind.Duct);
}

using Autodesk.Revit.DB;
using ClashWorksModule.Core;
#if !REVIT2019
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
#endif

namespace ClashWorksModule.Revit;

/// <summary>Trims a wall by the outer contour of its profile, where its parameters cannot.</summary>
internal static class ClashWallProfileTask
{
    // Walls whose change could not be rolled back; kept until Revit restarts.
    private static readonly HashSet<string> _failedRollbacks = [];

    public static bool RollbackFailed(Element element) => _failedRollbacks.Contains(element.UniqueId);

#if REVIT2019
    public static ClashAutoFixExecutionResult Execute(
        Document document, Wall wall, IReadOnlyList<PlanarFace> overlapFaces, Func<bool> isTrimmed, string clash) =>
        new(ClashAutoFixOutcome.Skipped, "Параметрами стену не подогнать, а профиль в Revit 2019 не редактируется.");
#else
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashWallProfileTask));

    /// <param name="overlapFaces">The faces of the overlap pieces on the exterior side of the wall.</param>
    /// <param name="isTrimmed">Whether the clash is gone and the wall lost the overlap volume, no more.</param>
    public static ClashAutoFixExecutionResult Execute(
        Document document, Wall wall, IReadOnlyList<PlanarFace> overlapFaces, Func<bool> isTrimmed, string clash)
    {
        if (wall.SketchId == ElementId.InvalidElementId && !wall.CanHaveProfileSketch())
        {
            return Skipped("Профиль этой стены не редактируется: исправьте вручную.");
        }

        // Not TransactionHelper.TryTransactionGroup: it drops the rollback status.
        using var group = new TransactionGroup(document, "Подрезка профиля стены");
        if (group.Start() != TransactionStatus.Started)
        {
            return Skipped("Не удалось начать транзакцию.");
        }

        string reason;
        try
        {
            if (Trim(document, wall, overlapFaces) is { } refusal)
            {
                reason = refusal;
            }
            else if (!isTrimmed())
            {
                reason = "После изменения пересечение осталось или стена потеряла лишний объём, изменение отменено.";
            }
            else if (group.Assimilate() == TransactionStatus.Committed)
            {
                _logger.LogInformation("Clash {Clash}: wall profile trimmed: wall={Wall}",
                    clash, ElementIdHelper.GetRaw(wall.Id));
                return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.Trimmed, "Профиль стены изменён.", wall.Id);
            }
            else
            {
                reason = "Revit не сохранил профиль стены.";
            }
        }
        catch (Exception ex) when (ex is ClashOpeningException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            _logger.LogWarning(ex, "Clash {Clash}: wall profile not trimmed: {Reason}; {Details}",
                clash, ex.Message, (ex as ClashOpeningException)?.Details);
            reason = ex is ClashOpeningException ? ex.Message : "Не удалось изменить профиль стены.";
        }

        if (!group.HasEnded() && group.RollBack() != TransactionStatus.RolledBack)
        {
            _failedRollbacks.Add(wall.UniqueId);
            return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.Failed,
                $"{reason} Изменение не удалось отменить: проверьте стену и отмените действие вручную.", Abort: true);
        }
        return Skipped(reason);

        static ClashAutoFixExecutionResult Skipped(string reason) => new(ClashAutoFixOutcome.Skipped, reason);
    }

    // Draws the new contour into the wall sketch; the reason it cannot, else null.
    private static string? Trim(Document document, Wall wall, IReadOnlyList<PlanarFace> overlapFaces)
    {
        if (wall.SketchId == ElementId.InvalidElementId
            && ClashOpeningTransaction.RunTransaction(document, "Эскиз стены", "Revit не создал профиль стены.",
                () =>
                {
                    wall.CreateProfileSketch();
                    return wall.Id;
                },
                rollBackCutFailures: true) is null)
        {
            return "Revit не создал профиль стены.";
        }

        var sketch = (Sketch)document.GetElement(wall.SketchId);
        if (NewContour(sketch, overlapFaces) is not { } curves)
        {
            return "Подрезка сделала бы отверстие или разделила стену: исправьте вручную.";
        }

        using var scope = new SketchEditScope(document, "Подрезка профиля стены");
        try
        {
            scope.Start(wall.SketchId);
            if (ClashOpeningTransaction.RunTransaction(document, "Контур стены", "Revit не изменил профиль стены.",
                    () => Draw(document, (Sketch)document.GetElement(wall.SketchId), curves) ? wall.Id : null,
                    rollBackCutFailures: true) is null)
            {
                return "Новый контур стены не замкнут: исправьте вручную.";
            }
            // Commit regenerates; Regenerate here would be outside a transaction and throw.
            scope.Commit(new ClashOpeningTransaction.RollBackTaskFailures { AnyCutFailure = true, DeleteWarnings = true });
            return null;
        }
        finally
        {
            if (scope.IsActive)
            {
                scope.Cancel();
            }
        }
    }

    // The profile without the overlap, cut as thin extrusions so that Revit does the 2D geometry.
    // Null unless only the outer loop changes and the wall stays in one piece.
    private static List<Curve>? NewContour(Sketch sketch, IReadOnlyList<PlanarFace> overlapFaces)
    {
        using Plane plane = sketch.SketchPlane.GetPlane();
        XYZ normal = plane.Normal;

        List<CurveLoop> before = sketch.Profile.Cast<CurveArray>()
            .Select(array => CurveLoop.Create(array.Cast<Curve>().ToList()))
            .ToList();
        Solid profile = GeometryCreationUtilities.CreateExtrusionGeometry(before, normal, 1);
        foreach (PlanarFace face in overlapFaces)
        {
            using Transform onPlane = Transform.CreateTranslation(normal * -(face.Origin - plane.Origin).DotProduct(normal));
            List<CurveLoop> loops = face.GetEdgesAsCurveLoops().Select(loop => CurveLoop.CreateViaTransform(loop, onPlane)).ToList();
            using Solid cut = GeometryCreationUtilities.CreateExtrusionGeometry(loops, normal, 1);
            Solid rest = BooleanOperationsUtils.ExecuteBooleanOperation(profile, cut, BooleanOperationsType.Difference);
            profile.Dispose();
            profile = rest;
        }

        IList<Solid> pieces = profile.Volume > ClashOpeningGeometry.MinimumIntersectionVolume
            ? SolidUtils.SplitVolumes(profile)
            : [];
        PlanarFace[] caps = pieces.SelectMany(piece => piece.Faces.OfType<PlanarFace>())
            .Where(face => face.FaceNormal.IsAlmostEqualTo(normal))
            .ToArray();
        using Transform back = Transform.CreateTranslation(normal.Negate());
        List<CurveLoop> after = caps.Length == 1
            ? caps[0].GetEdgesAsCurveLoops().Select(loop => CurveLoop.CreateViaTransform(loop, back)).ToList()
            : [];
        if (!ClashWallJoinRules.IsEdgeTrim(pieces.Count, before.Count, after.Count)
            || !Inner(before).All(curve => Inner(after).Any(other => IsSame(curve, other))))
        {
            return null;
        }
        return after.SelectMany(Merge).ToList();
    }

    // Every loop but the widest one.
    private static List<Curve> Inner(IReadOnlyList<CurveLoop> loops) =>
        loops.OrderByDescending(Extent).Skip(1).SelectMany(loop => loop).ToList();

    private static double Extent(CurveLoop loop)
    {
        XYZ[] points = loop.SelectMany(curve => curve.Tessellate()).ToArray();
        return new XYZ(
            points.Max(p => p.X) - points.Min(p => p.X),
            points.Max(p => p.Y) - points.Min(p => p.Y),
            points.Max(p => p.Z) - points.Min(p => p.Z)).GetLength();
    }

    private static bool IsSame(Curve first, Curve second)
    {
        XYZ a = first.GetEndPoint(0);
        XYZ b = first.GetEndPoint(1);
        XYZ c = second.GetEndPoint(0);
        XYZ d = second.GetEndPoint(1);
        return ((a.IsAlmostEqualTo(c) && b.IsAlmostEqualTo(d)) || (a.IsAlmostEqualTo(d) && b.IsAlmostEqualTo(c)))
            && first.Evaluate(0.5, true).IsAlmostEqualTo(second.Evaluate(0.5, true));
    }

    // A boolean leaves a straight side in several pieces; the sketch gets one line.
    private static List<Curve> Merge(CurveLoop loop)
    {
        List<Curve> curves = loop.ToList();
        for (int i = 0; curves.Count > 1 && i < curves.Count;)
        {
            int next = (i + 1) % curves.Count;
            if (curves[i] is Line first && curves[next] is Line second && first.Direction.IsAlmostEqualTo(second.Direction))
            {
                curves[i] = Line.CreateBound(first.GetEndPoint(0), second.GetEndPoint(1));
                curves.RemoveAt(next);
                i = 0;
                continue;
            }
            i++;
        }
        return curves;
    }

    // Keeps the lines that did not change and reshapes the ones that only got shorter or longer,
    // so that their constraints and dimensions survive. True when the sketch is left with closed loops.
    private static bool Draw(Document document, Sketch sketch, IReadOnlyList<Curve> curves)
    {
        List<ModelCurve> unused = sketch.GetAllElements().Select(document.GetElement).OfType<ModelCurve>().ToList();
        List<Curve> missing = [];
        foreach (Curve curve in curves)
        {
            int index = unused.FindIndex(item => IsSame(item.GeometryCurve, curve));
            if (index >= 0)
            {
                unused.RemoveAt(index);
            }
            else
            {
                missing.Add(curve);
            }
        }
        foreach (Curve curve in missing.ToArray())
        {
            int index = unused.FindIndex(item => IsSameLine(item.GeometryCurve, curve));
            if (index >= 0)
            {
                unused[index].SetGeometryCurve(curve, true);
                unused.RemoveAt(index);
                missing.Remove(curve);
            }
        }
        foreach (ModelCurve item in unused)
        {
            document.Delete(item.Id);
        }
        foreach (Curve curve in missing)
        {
            document.Create.NewModelCurve(curve, sketch.SketchPlane);
        }

        // An open loop shows a modal dialog at commit, whatever the failure preprocessor answers.
        XYZ[] ends = sketch.GetAllElements().Select(document.GetElement).OfType<ModelCurve>()
            .SelectMany(item => new[] { item.GeometryCurve.GetEndPoint(0), item.GeometryCurve.GetEndPoint(1) })
            .ToArray();
        return ends.All(end => ends.Count(other => other.IsAlmostEqualTo(end)) == 2);
    }

    private static bool IsSameLine(Curve existing, Curve wanted) =>
        existing is Line first && wanted is Line second
        && first.Direction.CrossProduct(second.Direction).IsZeroLength()
        && (second.GetEndPoint(0) - first.GetEndPoint(0)).CrossProduct(first.Direction).IsZeroLength();
#endif
}

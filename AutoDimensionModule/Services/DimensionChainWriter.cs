using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Общая механика NewDimension для периметральных и room-цепочек.</summary>
public static class DimensionChainWriter
{
    private const int MinReferences = 2;

    public static DimensionChainWriteResult CreateAll(
        Document doc,
        View view,
        IReadOnlyList<DimensionChainEvaluation> evaluations,
        ILogger? logger,
        string stepLabel)
    {
        int created = 0;
        int skippedZeroLength = 0;
        int skippedFewRefs = 0;
        int skippedApi = 0;
        int skippedDegenerate = 0;
        int skippedInvalidRefs = 0;

        for (int index = 0; index < evaluations.Count; index++)
        {
            DimensionChainEvaluation evaluation = evaluations[index];

            switch (evaluation.SkipReason)
            {
                case DimensionChainSkipReason.ZeroLength:
                    skippedZeroLength++;
                    continue;
                case DimensionChainSkipReason.FewReferences:
                    skippedFewRefs++;
                    continue;
            }

            if (evaluation.DimensionLine is null || evaluation.References is null)
            {
                skippedFewRefs++;
                continue;
            }

            // Отбрасываем ссылки, чья геометрия не пересекает размерную линию в плоскости вида,
            // ДО вызова NewDimension — иначе Revit поднимет предупреждение
            // "One or more dimension references are or have become invalid". Предикат Face.Intersect
            // покрывает все случаи: неверный offset, рассогласование по Z, неверная ориентация грани.
            ReferenceArray validReferences = FilterValidReferences(doc, evaluation.DimensionLine, evaluation.References);
            int dropped = evaluation.References.Size - validReferences.Size;
            skippedInvalidRefs += dropped;

            if (validReferences.Size < MinReferences)
            {
                skippedFewRefs++;

                if (dropped > 0)
                {
                    logger?.LogWarning(
                        "{Step} #{Index}: валидных refs={Valid} < {Min}, отброшено {Dropped} не пересекающих линию — пропуск",
                        stepLabel,
                        index,
                        validReferences.Size,
                        MinReferences,
                        dropped);
                }

                continue;
            }

            Dimension? dimension = null;

            try
            {
                dimension = doc.Create.NewDimension(view, evaluation.DimensionLine, validReferences);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                skippedApi++;
                logger?.LogWarning(
                    ex,
                    "{Step} #{Index}: NewDimension failed, refs={Refs}, L={LengthMm:F0} mm",
                    stepLabel,
                    index,
                    evaluation.ReferenceCount,
                    evaluation.LengthMm);
                continue;
            }

            if (!IsDegenerate(dimension))
            {
                created++;
                continue;
            }

            skippedDegenerate++;
            logger?.LogWarning(
                "{Step} #{Index}: вырожденный размер (refs={Refs}, L={LengthMm:F0} mm) — удалён",
                stepLabel,
                index,
                evaluation.ReferenceCount,
                evaluation.LengthMm);

            try
            {
                doc.Delete(dimension.Id);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogWarning(
                    ex,
                    "{Step} #{Index}: не удалось удалить вырожденный размер {ElementId}",
                    stepLabel,
                    index,
                    dimension.Id);
            }
        }

        int skipped = evaluations.Count - created;

        logger?.LogInformation(
            "{Step}: создано {Created} из {Total}" + (skipped > 0 ? " (пропущено {Skipped})" : string.Empty),
            stepLabel,
            created,
            evaluations.Count,
            skipped);

        if (skipped > 0)
        {
            // Только ненулевые причины, чтобы строка читалась без шума.
            string reasons = string.Join(", ", BuildSkipReasons(skippedZeroLength, skippedFewRefs, skippedApi, skippedDegenerate, skippedInvalidRefs));

            if (reasons.Length > 0)
            {
                logger?.LogWarning("{Step} причины пропуска: {Reasons}", stepLabel, reasons);
            }
        }

        return new DimensionChainWriteResult(
            created,
            evaluations.Count,
            skippedZeroLength,
            skippedFewRefs,
            skippedApi,
            skippedDegenerate,
            skippedInvalidRefs);
    }


    private static IEnumerable<string> BuildSkipReasons(
        int zeroLength, int fewRefs, int apiFailed, int degenerate, int invalidRefs)
    {
        if (zeroLength > 0)
        {
            yield return $"длина=0:{zeroLength}";
        }

        if (fewRefs > 0)
        {
            yield return $"refs<{MinReferences}:{fewRefs}";
        }

        if (invalidRefs > 0)
        {
            yield return $"invalid refs:{invalidRefs}";
        }

        if (degenerate > 0)
        {
            yield return $"вырождено:{degenerate}";
        }

        if (apiFailed > 0)
        {
            yield return $"API:{apiFailed}";
        }
    }


    /// <summary>
    /// Оставляет только те ссылки, чья грань действительно пересекает размерную линию в плоскости вида.
    /// Убирает предпосылку предупреждения "One or more dimension references are or have become invalid":
    /// Revit валиден для ссылки iff её геометрия пересекает Line. Невалидные — неверный offset,
    /// несовпадение по Z, грань неверной ориентации — здесь становятся Disjoint и отбрасываются.
    /// </summary>
    private static ReferenceArray FilterValidReferences(Document doc, Line dimLine, ReferenceArray references)
    {
        ReferenceArray valid = new();

        foreach (Reference reference in references)
        {
            if (doc.GetElement(reference) is not Element element)
            {
                continue;
            }

            if (element.GetGeometryObjectFromReference(reference) is not Face face)
            {
                continue;
            }

            SetComparisonResult intersection = face.Intersect(dimLine);

            if (intersection == SetComparisonResult.Disjoint)
            {
                continue;
            }

            // Coincident/Overlap/Subset/Superset/Equal — грань содержит или пересекает линию размера: валидно.
            // Unknown не означает невалидность — Revit не всегда разбирает сложные тела, оставляем такую ссылку.
            valid.Append(reference);
        }

        return valid;
    }


    /// <summary>Суммарная измеренная длина ~0 — все refs спроецировались в одну точку (грань неверной ориентации).</summary>
    private static bool IsDegenerate(Dimension dimension)
    {
        if (dimension.NumberOfSegments == 0)
        {
            return dimension.Value is not double value || Math.Abs(UnitManager.FootToMm(value)) < 1.0;
        }

        double totalMm = 0;

        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (segment.Value is double value)
            {
                totalMm += Math.Abs(UnitManager.FootToMm(value));
            }
        }

        return totalMm < 1.0;
    }


    public static DimensionChainEvaluation FewReferences(Line? dimLine, ReferenceArray references, double lengthMm) =>
        new(DimensionChainSkipReason.FewReferences, dimLine, references, references.Size, lengthMm);

    public static DimensionChainEvaluation Ready(Line dimLine, ReferenceArray references, double lengthMm) =>
        new(DimensionChainSkipReason.Ready, dimLine, references, references.Size, lengthMm);

    public static DimensionChainEvaluation ZeroLength() =>
        new(DimensionChainSkipReason.ZeroLength, null, null, 0, 0);

    public static bool HasMinimumReferences(int referenceCount) => referenceCount >= MinReferences;
}

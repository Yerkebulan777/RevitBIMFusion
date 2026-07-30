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

            try
            {
                doc.Create.NewDimension(view, evaluation.DimensionLine, evaluation.References);
                created++;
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
            }
        }

        logger?.LogInformation("{Step} итог: {Created}/{Total}", stepLabel, created, evaluations.Count);

        if (skippedZeroLength + skippedFewRefs + skippedApi > 0)
        {
            logger?.LogWarning(
                "{Step} пропуск: длина=0={ZeroLength}, refs<{MinReferences}={FewRefs}, API={ApiFailed}",
                stepLabel,
                skippedZeroLength,
                MinReferences,
                skippedFewRefs,
                skippedApi);
        }

        return new DimensionChainWriteResult(
            created,
            evaluations.Count,
            skippedZeroLength,
            skippedFewRefs,
            skippedApi);
    }


    public static DimensionChainEvaluation FewReferences(Line? dimLine, ReferenceArray references, double lengthMm) =>
        new(DimensionChainSkipReason.FewReferences, dimLine, references, references.Size, lengthMm);

    public static DimensionChainEvaluation Ready(Line dimLine, ReferenceArray references, double lengthMm) =>
        new(DimensionChainSkipReason.Ready, dimLine, references, references.Size, lengthMm);

    public static DimensionChainEvaluation ZeroLength() =>
        new(DimensionChainSkipReason.ZeroLength, null, null, 0, 0);

    public static bool HasMinimumReferences(int referenceCount) => referenceCount >= MinReferences;
}

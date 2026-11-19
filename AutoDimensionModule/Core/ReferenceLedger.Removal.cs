using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Stage 12 decisions after the ledger has split the chains into pieces: which pieces are dropped, which are split off as new lines, and whether the audit forces a rollback.
internal static partial class ReferenceLedger
{
    internal sealed record KeptPiece(LedgerPiece Piece, DimLine Source);

    internal sealed record SegmentRemoval(
        SegmentPlan Plan,
        KeptPiece[] Kept,
        int DroppedShort,
        int DroppedAuxiliary,
        ChainFact[] Retained,
        PlanVerification.Measurements Audit,
        int RequiredBefore,
        int RequiredAfter);

    /// <summary>
    /// Builds the segment plan, then drops pieces shortened below the minimum length or left with only Auxiliary faces.
    /// Revit-bound work is injected: scoring and quality of pieces and the Auxiliary-only test. The caller throws when <c>Audit.MustRollback</c>.
    /// </summary>
    internal static SegmentRemoval RemoveDuplicateSegments(
        ChainFact[] facts,
        double[] originalLengthsFt,
        Func<IReadOnlyList<LedgerPiece>, DimLine?[]> scorePieces,
        Func<IReadOnlyList<LedgerPiece>, PlanKey?> evaluateResult,
        Func<LedgerPiece, bool> hasOnlyAuxiliaryFaces,
        Action<string> log)
    {
        SegmentPlan plan = BuildSegments(facts, scorePieces, evaluateResult, log, IsShortened);
        for (int chain = 0; chain < facts.Length; chain++)
        {
            if (!plan.Pieces.Any(piece => piece.Chain == chain))
            {
                log("#" + facts[chain].TraceId + " no pieces left: witnesses " + facts[chain].Witnesses.Count);
            }
        }

        var kept = new List<LedgerPiece>();
        int droppedShort = 0;
        int droppedAuxiliary = 0;
        foreach (LedgerPiece piece in plan.Pieces)
        {
            if (IsShortened(piece))
            {
                droppedShort++;
                log("#" + facts[piece.Chain].TraceId + " dropped: shortened line below minimum length");
            }
            else if (hasOnlyAuxiliaryFaces(piece))
            {
                droppedAuxiliary++;
                log("#" + facts[piece.Chain].TraceId + " dropped: only Auxiliary faces left (" + piece.References.Length + " refs)");
            }
            else
            {
                kept.Add(piece);
            }
        }

        var survivors = new List<KeptPiece>(kept.Count);
        foreach (LedgerPiece piece in kept)
        {
            int parent = facts[piece.Chain].TraceId;
            if (piece.Source is not DimLine source)
            {
                throw new InvalidOperationException($"Не удалось пересчитать оставшиеся грани цепочки #{parent}.");
            }

            survivors.Add(new KeptPiece(piece, source));
        }

        // Audit stays on plan.Pieces: deliberate drops must not roll the view back.
        (ChainFact[] retained, PlanVerification.Measurements audit) = plan.Audit(facts);
        return new SegmentRemoval(
            plan,
            [.. survivors],
            droppedShort,
            droppedAuxiliary,
            retained,
            audit,
            PlanCoverage.CollectMeasuredPairs(facts).Count,
            PlanCoverage.CollectMeasuredPairs(retained).Count);

        bool IsShortened(LedgerPiece piece) => piece.Source is DimLine source && IsShortenedBelowMinimum(originalLengthsFt[piece.Chain], source.Length);
    }
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

// Stage 13 decisions on top of the ledger plan: drop short, drop Auxiliary-only, audit as a value.
public sealed class ReferenceLedgerRemovalTests
{
    private const double OriginalLengthFt = 10;

    [Fact]
    public void SurvivingChainKeepsItsPieceAndScoredSource()
    {
        ChainFact[] facts = [Chain(7, 0, 1000)];
        var source = Source(OriginalLengthFt);
        List<string> log = [];

        ReferenceLedger.SegmentRemoval removal = Remove(facts, _ => source, hasOnlyAuxiliaryFaces: _ => false, log);

        ReferenceLedger.KeptPiece kept = Assert.Single(removal.Kept);
        Assert.Same(source, kept.Source);
        Assert.Equal(0, kept.Piece.Chain);
        Assert.Equal(0, removal.DroppedShort);
        Assert.Equal(0, removal.DroppedAuxiliary);
        Assert.False(removal.Audit.MustRollback);
        Assert.Empty(log);
    }

    [Fact]
    public void PieceShortenedBelowMinimumIsDroppedCountedAndLogged()
    {
        ChainFact[] facts = [Chain(7, 0, 1000)];
        List<string> log = [];

        ReferenceLedger.SegmentRemoval removal = Remove(facts, _ => Source(0.1), hasOnlyAuxiliaryFaces: _ => false, log);

        Assert.Empty(removal.Kept);
        Assert.Equal(1, removal.DroppedShort);
        Assert.Equal(0, removal.DroppedAuxiliary);
        Assert.Contains("#7 dropped: shortened line below minimum length", log);
        Assert.False(removal.Audit.MustRollback);
    }

    [Fact]
    public void PieceWithOnlyAuxiliaryFacesIsDroppedCountedAndLogged()
    {
        ChainFact[] facts = [Chain(7, 0, 1000)];
        List<string> log = [];

        ReferenceLedger.SegmentRemoval removal = Remove(facts, _ => Source(OriginalLengthFt), hasOnlyAuxiliaryFaces: _ => true, log);

        Assert.Empty(removal.Kept);
        Assert.Equal(0, removal.DroppedShort);
        Assert.Equal(1, removal.DroppedAuxiliary);
        Assert.Contains("#7 dropped: only Auxiliary faces left (2 refs)", log);
        Assert.False(removal.Audit.MustRollback);
    }

    [Fact]
    public void ShortPieceIsNotAskedAboutAuxiliaryFaces()
    {
        ChainFact[] facts = [Chain(7, 0, 1000)];
        int asked = 0;

        ReferenceLedger.SegmentRemoval removal = Remove(facts, _ => Source(0.1), hasOnlyAuxiliaryFaces: _ => { asked++; return true; }, []);

        Assert.Equal(1, removal.DroppedShort);
        Assert.Equal(0, removal.DroppedAuxiliary);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void PieceWithoutAScoredSourceFailsFast()
    {
        ChainFact[] facts = [Chain(7, 0, 1000)];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Remove(facts, _ => null, hasOnlyAuxiliaryFaces: _ => false, []));

        Assert.Contains("#7", error.Message);
    }

    private static ReferenceLedger.SegmentRemoval Remove(
        ChainFact[] facts,
        Func<ReferenceLedger.LedgerPiece, DimLine?> source,
        Func<ReferenceLedger.LedgerPiece, bool> hasOnlyAuxiliaryFaces,
        List<string> log) =>
        ReferenceLedger.RemoveDuplicateSegments(
            facts,
            [.. facts.Select(static _ => OriginalLengthFt)],
            pieces => [.. pieces.Select(source)],
            _ => new PlanKey(0, 0, 0, 0),
            hasOnlyAuxiliaryFaces,
            log.Add);

    private static DimLine Source(double lengthFt) => new(XYZ.BasisX, XYZ.BasisY, 0, lengthFt, 0, []);

    private static ChainFact Chain(int traceId, params double[] positions) =>
        new(0, false, 1, 0, 0, [.. positions.Select(x => new WitnessFact(x, -100, 100, (long)x + 1, WitnessHost.Along) { Weight = BoundaryWeight.Brickwork })],
            [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000))
        {
            TraceId = traceId,
            ShiftNormal = new LabelPoint(0, 1),
        };
}

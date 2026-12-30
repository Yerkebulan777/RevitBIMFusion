using AutoDimensionModule.Lines;

namespace AutoDimensionModule.TextLayout;

/// <summary>Непрозрачное состояние решателя между симуляциями: индексы препятствий и пул кандидатов.
/// Решатель сам решает, что в нём кешировать; вызывающий только передаёт его обратно в ArrangeLabels
/// (PlanEvaluation держит один workspace на прогон и переживает тысячи симуляций).</summary>
internal sealed class LabelLayoutWorkspace
{
    // Только решатель: ключи — по ссылке на список препятствий (алиасинг списков — часть контракта входа).
    internal Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes { get; } = [];

    // Только решатель.
    internal LabelBatchLayout.CandidateCache Candidates { get; } = new();

    internal int Misses => Candidates.Misses;
}

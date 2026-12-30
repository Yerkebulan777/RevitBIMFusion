namespace AutoDimensionModule.Dimensions;

/// <summary>Per-run lookup from a face's stable key to its Revit-bound <see cref="PlanLineDimensioner.PickedFace"/>; lines carry only the keys.</summary>
internal sealed class FaceTable
{
    private readonly Dictionary<string, PlanLineDimensioner.PickedFace> _faces = new(StringComparer.Ordinal);

    internal void Add(PlanLineDimensioner.PickedFace face) => _faces[face.StableKey] = face;

    internal List<PlanLineDimensioner.PickedFace> Resolve(IEnumerable<string> keys)
        => [.. keys.Select(key => _faces.TryGetValue(key, out PlanLineDimensioner.PickedFace face)
            ? face
            : throw new InvalidOperationException($"Face '{key}' is not in the face table."))];
}

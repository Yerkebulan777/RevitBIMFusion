using AutoDimensionModule.Core;

namespace AutoDimensionModule.Models;

internal enum BoundaryWeight
{
    Insulation = 1,
    RoomHole = 2,
    Brickwork = 3,
    Auxiliary = 4,
    Invisible = 5,
}

// Голос элемента списка линии: его вес по резолверу и причина.
internal readonly record struct BoundaryWeightVote(BoundaryWeight Weight, string Why);

internal static class BoundaryWeightExtensions
{
    internal static BoundaryWeight NormalizeUnknown(this BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation or BoundaryWeight.RoomHole or BoundaryWeight.Brickwork
            or BoundaryWeight.Auxiliary or BoundaryWeight.Invisible => weight,
        _ => BoundaryWeight.Invisible,
    };

    internal static bool CanRemoveForTextLayout(this BoundaryWeight weight)
        => weight is not (BoundaryWeight.Insulation or BoundaryWeight.RoomHole or BoundaryWeight.Brickwork);

    public static double GetMinLengthMm(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => DimensionThresholds.InsulationMinLengthMm,
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, null),
        };

    public static double GetMinLengthMm(this BoundaryWeight weight, bool cardinal)
        => weight.GetMinLengthMm();

    // Вес линии: у какого веса больше элементов списка, тот и вес; ничья — более приоритетный (меньший номер).
    // Хост — элемент победившего веса: прежний HostId, если он среди них, иначе меньший положительный Id.
    internal static (BoundaryWeight Weight, long HostId, string Why)? ElectLineWeight(
        IEnumerable<KeyValuePair<long, BoundaryWeightVote>> votes, long preferredHostId)
    {
        var byWeight = new Dictionary<BoundaryWeight, List<(long Id, string Why)>>();
        foreach (KeyValuePair<long, BoundaryWeightVote> pair in votes)
        {
            BoundaryWeight weight = pair.Value.Weight.NormalizeUnknown();
            if (!byWeight.TryGetValue(weight, out List<(long Id, string Why)>? list))
            {
                byWeight[weight] = list = [];
            }

            list.Add((pair.Key, pair.Value.Why));
        }

        if (byWeight.Count == 0)
        {
            return null;
        }

        BoundaryWeight elected = byWeight
            .OrderByDescending(static pair => pair.Value.Count)
            .ThenBy(static pair => pair.Key)
            .First().Key;
        List<(long Id, string Why)> winners = byWeight[elected];
        (long Id, string Why) host = winners.Find(entry => entry.Id == preferredHostId && entry.Id > 0);
        if (host.Id == 0)
        {
            host = winners.Where(static entry => entry.Id > 0).OrderBy(static entry => entry.Id).FirstOrDefault();
        }

        return host.Id > 0 ? (elected, host.Id, host.Why) : (elected, 0, winners[0].Why);
    }
}

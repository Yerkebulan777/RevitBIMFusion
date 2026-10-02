namespace AutoDimensionModule.Core;

// Грани размера линий с общим BoundaryElementId. Ключ грани — stable representation.
internal static class SharedReferenceDuplicates
{
    // counts[i] — сколько различных граней линии i есть ещё хотя бы у одной линии с общим Id.
    internal static int[] Count(IReadOnlyList<long[]> ids, IReadOnlyList<string[]> faces)
    {
        var byFace = new Dictionary<string, List<int>>();
        for (int i = 0; i < faces.Count; i++)
        {
            foreach (string key in faces[i].Distinct())
            {
                if (key.Length == 0)
                {
                    continue;
                }

                if (!byFace.TryGetValue(key, out List<int>? owners))
                {
                    owners = [];
                    byFace[key] = owners;
                }

                owners.Add(i);
            }
        }

        HashSet<long>[] sets = [.. ids.Select(static row => new HashSet<long>(row))];
        var counts = new int[faces.Count];
        for (int i = 0; i < faces.Count; i++)
        {
            foreach (string key in faces[i].Distinct())
            {
                if (!byFace.TryGetValue(key, out List<int>? owners))
                {
                    continue;
                }

                foreach (int other in owners)
                {
                    if (other != i && sets[i].Overlaps(sets[other]))
                    {
                        counts[i]++;
                        break;
                    }
                }
            }
        }

        return counts;
    }
}

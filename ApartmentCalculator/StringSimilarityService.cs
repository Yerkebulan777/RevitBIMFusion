namespace ApartmentCalculator
{
    // ============================================================================
    // STRING SIMILARITY SERVICE (Levenshtein Distance)
    // ============================================================================

    public class StringSimilarityService
    {
        public static int ComputeLevenshteinDistance(string source, string target)
        {
            if (string.IsNullOrEmpty(source))
            {
                return target?.Length ?? 0;
            }

            if (string.IsNullOrEmpty(target))
            {
                return source.Length;
            }

            int[,] distance = new int[source.Length + 1, target.Length + 1];

            for (int i = 0; i <= source.Length; i++)
            {
                distance[i, 0] = i;
            }

            for (int j = 0; j <= target.Length; j++)
            {
                distance[0, j] = j;
            }

            for (int i = 1; i <= source.Length; i++)
            {
                for (int j = 1; j <= target.Length; j++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;
                    distance[i, j] = Math.Min(Math.Min(distance[i - 1, j] + 1, distance[i, j - 1] + 1),
                        distance[i - 1, j - 1] + cost
                    );
                }
            }

            return distance[source.Length, target.Length];
        }

        public static double ComputeSimilarity(string source, string target)
        {
            int maxLen = Math.Max(source.Length, target.Length);
            if (maxLen == 0)
            {
                return 1.0;
            }

            int distance = ComputeLevenshteinDistance(source, target);
            return 1.0 - ((double)distance / maxLen);
        }

        public static (string bestMatch, double similarity) FindBestMatch(string input, IEnumerable<string> candidates)
        {
            string? bestMatch = null;
            double bestSimilarity = 0;

            foreach (string candidate in candidates)
            {
                double similarity = ComputeSimilarity(
                    input.ToLower().Trim(),
                    candidate.ToLower().Trim()
                );

                if (similarity > bestSimilarity)
                {
                    bestSimilarity = similarity;
                    bestMatch = candidate;
                }
            }

            return (bestMatch!, bestSimilarity!);
        }
    }
}

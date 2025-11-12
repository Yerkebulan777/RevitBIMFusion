namespace CommonUtils.Helpers
{
    public static class StingSimilarityHelper
    {
        private const double DefaultThreshold = 0.75;
        private const double PerfectMatch = 1.0;
        private const double NoMatch = 0.0;

        /// <summary>
        /// Находит наиболее похожую строку из списка кандидатов с использованием порога по умолчанию (0.75).
        /// </summary>
        public static bool TryFindBestMatch(string input, IEnumerable<string> candidates, out string? bestMatch)
        {
            return FindBestMatch(input, candidates, DefaultThreshold, out bestMatch);
        }

        /// <summary>
        /// Находит наиболее похожую строку из списка кандидатов с пользовательским порогом схожести.
        /// </summary>
        public static bool FindBestMatch(string input, IEnumerable<string> candidates, double threshold, out string? bestMatch)
        {
            string normalizedInput = input.Trim();
            double bestSimilarity = NoMatch;
            bool foundMatch = false;
            bestMatch = null;

            foreach (string candidate in candidates)
            {
                string? normalized = candidate?.Trim();
                if (string.IsNullOrEmpty(normalized))
                {
                    continue;
                }

                if (normalizedInput == normalized)
                {
                    bestMatch = candidate;
                    return true;
                }

                double currentSimilarity = ComputeSimilarityInternal(normalizedInput, normalized!);

                if (currentSimilarity > bestSimilarity && currentSimilarity > threshold)
                {
                    bestSimilarity = currentSimilarity;
                    bestMatch = candidate;
                    foundMatch = true;
                }
            }

            return foundMatch;
        }

        /// <summary>
        /// Вычисляет схожесть для уже нормализованных строк
        /// </summary>
        private static double ComputeSimilarityInternal(string normalizedSource, string normalizedTarget)
        {
            int maxLen = Math.Max(normalizedSource.Length, normalizedTarget.Length);
            if (maxLen == 0)
            {
                return PerfectMatch;
            }

            int distance = ComputeDistanceInternal(normalizedSource, normalizedTarget);
            return PerfectMatch - (double)distance / maxLen;
        }

        /// <summary>
        /// Вычисляет расстояние для уже нормализованных строк
        /// </summary>
        private static int ComputeDistanceInternal(string source, string target)
        {
            if (source.Length == 0)
            {
                return target.Length;
            }

            if (target.Length == 0)
            {
                return source.Length;
            }

            if (source.Length > target.Length)
            {
                (source, target) = (target, source);
            }

            int[] previousRow = new int[source.Length + 1];
            int[] currentRow = new int[source.Length + 1];

            for (int i = 0; i <= source.Length; i++)
            {
                previousRow[i] = i;
            }

            for (int j = 1; j <= target.Length; j++)
            {
                currentRow[0] = j;

                for (int i = 1; i <= source.Length; i++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;
                    currentRow[i] = Math.Min(Math.Min(currentRow[i - 1] + 1, previousRow[i] + 1), previousRow[i - 1] + cost);
                }

                (previousRow, currentRow) = (currentRow, previousRow);
            }

            return previousRow[source.Length];
        }



    }
}

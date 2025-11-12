using System;
using System.Collections.Generic;
using System.Linq;

namespace ApartmentCalculator
{
    // ============================================================================
    // STRING SIMILARITY SERVICE (Levenshtein Distance) - IMPROVED VERSION
    // ============================================================================

    /// <summary>
    /// Интерфейс для сервисов вычисления схожести строк
    /// </summary>
    public interface IStringSimilarityService
    {
        /// <summary>
        /// Вычисляет расстояние между двумя строками
        /// </summary>
        int ComputeDistance(string source, string target);

        /// <summary>
        /// Вычисляет коэффициент схожести (0.0 - 1.0)
        /// </summary>
        double ComputeSimilarity(string source, string target);

        /// <summary>
        /// Находит наиболее похожую строку из списка кандидатов
        /// </summary>
        SimilarityResult FindBestMatch(string input, IEnumerable<string> candidates);
    }

    /// <summary>
    /// Результат поиска наиболее похожей строки
    /// </summary>
    public readonly struct SimilarityResult
    {
        public string? BestMatch { get; }
        public double Similarity { get; }
        public bool HasMatch => BestMatch != null;

        public SimilarityResult(string? bestMatch, double similarity)
        {
            BestMatch = bestMatch;
            Similarity = similarity;
        }

        public void Deconstruct(out string? bestMatch, out double similarity)
        {
            bestMatch = BestMatch;
            similarity = Similarity;
        }
    }

    /// <summary>
    /// Сервис вычисления схожести строк на основе расстояния Левенштейна.
    /// Оптимизирован для производительности и безопасности.
    /// </summary>
    public class LevenshteinSimilarityService : IStringSimilarityService
    {
        private const double PerfectMatch = 1.0;
        private const double NoMatch = 0.0;
        private const double DefaultThreshold = 0.0;

        private readonly bool _caseSensitive;
        private readonly bool _trimWhitespace;
        private readonly double _minimumThreshold;

        /// <summary>
        /// Создает экземпляр сервиса с настройками по умолчанию
        /// </summary>
        public LevenshteinSimilarityService()
            : this(caseSensitive: false, trimWhitespace: true, minimumThreshold: DefaultThreshold)
        {
        }

        /// <summary>
        /// Создает экземпляр сервиса с пользовательскими настройками
        /// </summary>
        /// <param name="caseSensitive">Учитывать регистр при сравнении</param>
        /// <param name="trimWhitespace">Обрезать пробелы перед сравнением</param>
        /// <param name="minimumThreshold">Минимальный порог схожести (0.0 - 1.0)</param>
        public LevenshteinSimilarityService(bool caseSensitive, bool trimWhitespace, double minimumThreshold = DefaultThreshold)
        {
            if (minimumThreshold < 0.0 || minimumThreshold > 1.0)
                throw new ArgumentOutOfRangeException(nameof(minimumThreshold), "Threshold must be between 0.0 and 1.0");

            _caseSensitive = caseSensitive;
            _trimWhitespace = trimWhitespace;
            _minimumThreshold = minimumThreshold;
        }

        /// <summary>
        /// Вычисляет расстояние Левенштейна между двумя строками.
        /// Использует оптимизацию памяти O(min(n,m)) вместо O(n×m).
        /// </summary>
        /// <param name="source">Исходная строка</param>
        /// <param name="target">Целевая строка</param>
        /// <returns>Минимальное количество операций (вставка, удаление, замена) для преобразования source в target</returns>
        /// <exception cref="ArgumentNullException">Если source или target равны null</exception>
        /// <example>
        /// <code>
        /// var service = new LevenshteinSimilarityService();
        /// int distance = service.ComputeDistance("kitten", "sitting"); // Вернет 3
        /// </code>
        /// </example>
        public int ComputeDistance(string source, string target)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));

            source = NormalizeString(source);
            target = NormalizeString(target);

            if (source.Length == 0) return target.Length;
            if (target.Length == 0) return source.Length;

            // Оптимизация: короткая строка всегда в качестве первой
            if (source.Length > target.Length)
            {
                (source, target) = (target, source);
            }

            // Используем два одномерных массива вместо двумерного
            int[] previousRow = new int[source.Length + 1];
            int[] currentRow = new int[source.Length + 1];

            // Инициализация первой строки
            for (int i = 0; i <= source.Length; i++)
                previousRow[i] = i;

            // Вычисление расстояния
            for (int j = 1; j <= target.Length; j++)
            {
                currentRow[0] = j;

                for (int i = 1; i <= source.Length; i++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;
                    
                    currentRow[i] = Math.Min(
                        Math.Min(
                            currentRow[i - 1] + 1,      // Вставка
                            previousRow[i] + 1          // Удаление
                        ),
                        previousRow[i - 1] + cost       // Замена
                    );
                }

                // Swap rows
                (previousRow, currentRow) = (currentRow, previousRow);
            }

            return previousRow[source.Length];
        }

        /// <summary>
        /// Вычисляет коэффициент схожести между двумя строками.
        /// </summary>
        /// <param name="source">Исходная строка</param>
        /// <param name="target">Целевая строка</param>
        /// <returns>Значение от 0.0 (полное несовпадение) до 1.0 (полное совпадение)</returns>
        /// <exception cref="ArgumentNullException">Если source или target равны null</exception>
        /// <example>
        /// <code>
        /// var service = new LevenshteinSimilarityService();
        /// double similarity = service.ComputeSimilarity("hello", "hallo"); // Вернет ~0.8
        /// </code>
        /// </example>
        public double ComputeSimilarity(string source, string target)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));

            source = NormalizeString(source);
            target = NormalizeString(target);

            int maxLen = Math.Max(source.Length, target.Length);
            if (maxLen == 0)
                return PerfectMatch;

            int distance = ComputeDistance(source, target);
            return PerfectMatch - ((double)distance / maxLen);
        }

        /// <summary>
        /// Находит наиболее похожую строку из списка кандидатов.
        /// </summary>
        /// <param name="input">Строка для поиска</param>
        /// <param name="candidates">Список строк-кандидатов</param>
        /// <returns>Структура с лучшим совпадением и коэффициентом схожести</returns>
        /// <exception cref="ArgumentNullException">Если input или candidates равны null</exception>
        /// <exception cref="ArgumentException">Если input является пустой строкой</exception>
        /// <example>
        /// <code>
        /// var service = new LevenshteinSimilarityService();
        /// var candidates = new[] { "apple", "application", "apply" };
        /// var result = service.FindBestMatch("aple", candidates);
        /// Console.WriteLine($"Лучшее совпадение: {result.BestMatch} ({result.Similarity:P})");
        /// </code>
        /// </example>
        public SimilarityResult FindBestMatch(string input, IEnumerable<string> candidates)
        {
            if (input == null)
                throw new ArgumentNullException(nameof(input));
            
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));

            string normalizedInput = NormalizeString(input);
            
            if (string.IsNullOrEmpty(normalizedInput))
                throw new ArgumentException("Input cannot be empty after normalization", nameof(input));

            // Материализуем и нормализуем коллекцию один раз
            var normalizedCandidates = candidates
                .Where(c => c != null)
                .Select(c => (original: c, normalized: NormalizeString(c)))
                .Where(c => !string.IsNullOrEmpty(c.normalized))
                .ToList();

            if (normalizedCandidates.Count == 0)
                return new SimilarityResult(null, NoMatch);

            string? bestMatch = null;
            double bestSimilarity = NoMatch;

            foreach (var (original, normalized) in normalizedCandidates)
            {
                // Быстрая проверка на точное совпадение
                if (normalizedInput == normalized)
                    return new SimilarityResult(original, PerfectMatch);

                double similarity = ComputeSimilarityInternal(normalizedInput, normalized);

                if (similarity > bestSimilarity && similarity >= _minimumThreshold)
                {
                    bestSimilarity = similarity;
                    bestMatch = original;
                }
            }

            return new SimilarityResult(bestMatch, bestSimilarity);
        }

        /// <summary>
        /// Вычисляет схожесть для уже нормализованных строк (без повторной нормализации)
        /// </summary>
        private double ComputeSimilarityInternal(string normalizedSource, string normalizedTarget)
        {
            int maxLen = Math.Max(normalizedSource.Length, normalizedTarget.Length);
            if (maxLen == 0)
                return PerfectMatch;

            int distance = ComputeDistanceInternal(normalizedSource, normalizedTarget);
            return PerfectMatch - ((double)distance / maxLen);
        }

        /// <summary>
        /// Вычисляет расстояние для уже нормализованных строк (без валидации и нормализации)
        /// </summary>
        private int ComputeDistanceInternal(string source, string target)
        {
            if (source.Length == 0) return target.Length;
            if (target.Length == 0) return source.Length;

            if (source.Length > target.Length)
            {
                (source, target) = (target, source);
            }

            int[] previousRow = new int[source.Length + 1];
            int[] currentRow = new int[source.Length + 1];

            for (int i = 0; i <= source.Length; i++)
                previousRow[i] = i;

            for (int j = 1; j <= target.Length; j++)
            {
                currentRow[0] = j;

                for (int i = 1; i <= source.Length; i++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;
                    currentRow[i] = Math.Min(
                        Math.Min(currentRow[i - 1] + 1, previousRow[i] + 1),
                        previousRow[i - 1] + cost
                    );
                }

                (previousRow, currentRow) = (currentRow, previousRow);
            }

            return previousRow[source.Length];
        }

        /// <summary>
        /// Нормализует строку согласно настройкам сервиса
        /// </summary>
        private string NormalizeString(string input)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            string result = input;

            if (_trimWhitespace)
                result = result.Trim();

            if (!_caseSensitive)
                result = result.ToLowerInvariant();

            return result;
        }
    }

    /// <summary>
    /// Статический класс для быстрого доступа к функциям схожести
    /// (сохранен для обратной совместимости)
    /// </summary>
    public static class StringSimilarityService
    {
        private static readonly LevenshteinSimilarityService DefaultService = new();

        /// <summary>
        /// Вычисляет расстояние Левенштейна (использует настройки по умолчанию)
        /// </summary>
        public static int ComputeLevenshteinDistance(string source, string target)
        {
            return DefaultService.ComputeDistance(source, target);
        }

        /// <summary>
        /// Вычисляет коэффициент схожести (использует настройки по умолчанию)
        /// </summary>
        public static double ComputeSimilarity(string source, string target)
        {
            return DefaultService.ComputeSimilarity(source, target);
        }

        /// <summary>
        /// Находит лучшее совпадение (использует настройки по умолчанию)
        /// </summary>
        public static (string? bestMatch, double similarity) FindBestMatch(string input, IEnumerable<string> candidates)
        {
            var result = DefaultService.FindBestMatch(input, candidates);
            return (result.BestMatch, result.Similarity);
        }
    }
}

using System;
using F23.StringSimilarity;

namespace RevitFileProcessing
{
    /// <summary>
    /// Вспомогательный класс для вычисления схожести строк
    /// Использует алгоритм Ратклиффа-Оберхелпа (Ratcliff-Obershelp)
    /// через NuGet пакет F23.StringSimilarity
    /// 
    /// Этот алгоритм аналогичен Python difflib.SequenceMatcher.ratio()
    /// </summary>
    public static class StringSimilarityHelper
    {
        // Статический экземпляр алгоритма для переиспользования
        private static readonly RatcliffObershelp _algorithm = new RatcliffObershelp();

        /// <summary>
        /// Вычисляет коэффициент схожести между двумя строками
        /// 
        /// Алгоритм Ратклиффа-Оберхелпа:
        /// 1. Находит наибольшую общую подпоследовательность (LCS)
        /// 2. Рекурсивно ищет совпадения слева и справа от LCS
        /// 3. Возвращает: 2.0 * matches / (length(s1) + length(s2))
        /// 
        /// Временная сложность: O(n*m) в худшем случае
        /// Пространственная сложность: O(n*m)
        /// </summary>
        /// <param name="text1">Первая строка для сравнения</param>
        /// <param name="text2">Вторая строка для сравнения</param>
        /// <returns>Коэффициент схожести от 0.0 (полностью разные) до 1.0 (идентичные)</returns>
        public static double CalculateSimilarity(string text1, string text2)
        {
            // Проверка на null или пустые строки
            if (string.IsNullOrEmpty(text1) && string.IsNullOrEmpty(text2))
            {
                return 1.0; // Обе пустые - считаем идентичными
            }

            if (string.IsNullOrEmpty(text1) || string.IsNullOrEmpty(text2))
            {
                return 0.0; // Одна пустая - нет совпадений
            }

            // Вычисляем схожесть через алгоритм Ратклиффа-Оберхелпа
            // Результат в диапазоне [0.0, 1.0]
            return _algorithm.Similarity(text1, text2);
        }

        /// <summary>
        /// Вычисляет расстояние между строками (инверсия схожести)
        /// </summary>
        /// <param name="text1">Первая строка</param>
        /// <param name="text2">Вторая строка</param>
        /// <returns>Расстояние от 0.0 (идентичные) до 1.0 (полностью разные)</returns>
        public static double CalculateDistance(string text1, string text2)
        {
            return 1.0 - CalculateSimilarity(text1, text2);
        }

        /// <summary>
        /// Проверяет, превышает ли схожесть строк заданный порог
        /// </summary>
        /// <param name="text1">Первая строка</param>
        /// <param name="text2">Вторая строка</param>
        /// <param name="threshold">Минимальный порог схожести (0.0-1.0)</param>
        /// <returns>True если схожесть >= threshold</returns>
        public static bool IsSimilarAboveThreshold(string text1, string text2, double threshold)
        {
            if (threshold < 0.0 || threshold > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(threshold), 
                    "Threshold must be between 0.0 and 1.0");
            }

            return CalculateSimilarity(text1, text2) >= threshold;
        }
    }
}

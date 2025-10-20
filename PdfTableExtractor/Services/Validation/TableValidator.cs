using PdfTableExtractor.Models;

namespace PdfTableExtractor.Services.Validation
{
    /// <summary>
    /// Two-stage table validator (Fast Rejection + Deep Analysis).
    /// Complexity: O(n × m), where n - row count, m - column count.
    /// </summary>
    public class TableValidator
    {
        /// <summary>
        /// Numeric thresholds for domain-specific validation used by <see cref="TableValidator"/>.
        /// </summary>
        public static class Thresholds
        {
            /// <summary>
            /// Maximum text length still considered "short" cell content (labels, flags, markers).
            /// </summary>
            public const int LENGTH_SHORT_THRESHOLD = 10;

            /// <summary>
            /// Maximum text length categorizing cell content as "medium" before transitioning to long text.
            /// </summary>
            public const int LENGTH_MEDIUM_THRESHOLD = 50;

            /// <summary>
            /// Acceptable column count difference between rows to consider them structurally consistent.
            /// </summary>
            public const int COLUMN_COUNT_TOLERANCE = 1;

            /// <summary>
            /// Maximum column count where structure is still considered a list rather than a table.
            /// </summary>
            public const int MAX_COLUMNS_FOR_LIST_PATTERN = 2;

            /// <summary>
            /// Minimum number of filled cells in row required to trigger "list" pattern analysis.
            /// </summary>
            public const int MIN_CELLS_FOR_LIST_ANALYSIS = 2;

            /// <summary>
            /// Minimum sample count sufficient for meaningful deviation and variance calculations.
            /// </summary>
            public const int MIN_SAMPLE_COUNT_FOR_DEVIATION = 2;
        }

        /// <summary>
        /// Call parameters configuring validation thresholds.
        /// </summary>
        private readonly TableFilterOptions _options;

        public TableValidator(TableFilterOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>
        /// Determines whether a set of rows constitutes a table.
        /// </summary>
        /// <param name="rows">List of rows to analyze.</param>
        /// <returns>true if structure resembles a table; false if it's ordered text.</returns>
        public bool IsTable(List<TableRow> rows)
        {
            // Edge case: null or empty list
            if (rows == null || rows.Count == 0)
            {
                return false;
            }

            // Stage 1: Fast Rejection
            if (!PassesFastRejection(rows))
            {
                return false;
            }

            // Stage 2: Deep Analysis
            double tableScore = CalculateTableScore(rows);
            return tableScore >= _options.MinTableScore;
        }

        #region Fast Rejection Stage

        /// <summary>
        /// Fast rejection of obvious non-tables (O(n)).
        /// </summary>
        private bool PassesFastRejection(List<TableRow> rows)
        {
            // 1. Column consistency check
            if (!CheckColumnConsistency(rows))
            {
                return false;
            }

            // 2. Exclude single-column structures
            if (!CheckMinimumColumns(rows))
            {
                return false;
            }

            // 3. List pattern detection
            if (DetectListPattern(rows))
            {
                return false;
            }

            // 4. Minimum fill ratio check
            return CheckCellFillRatio(rows);
        }

        /// <summary>
        /// Verifies that 80%+ rows have same column count (±1).
        /// </summary>
        private bool CheckColumnConsistency(List<TableRow> rows)
        {
            Dictionary<int, int> columnCounts = [];
            int maxCount = 0;
            int maxColumns = 0;

            foreach (TableRow row in rows)
            {
                int count = row.Cells.Count;
                int newCount = (columnCounts.TryGetValue(count, out int val) ? val : 0) + 1;
                columnCounts[count] = newCount;

                if (newCount > maxCount)
                {
                    maxCount = newCount;
                    maxColumns = count;
                }
            }

            // Count rows with ±1 column from mode
            int consistentRows = 0;
            foreach (KeyValuePair<int, int> kvp in columnCounts)
            {
                if (Math.Abs(kvp.Key - maxColumns) <= Thresholds.COLUMN_COUNT_TOLERANCE)
                {
                    consistentRows += kvp.Value;
                }
            }

            double ratio = (double)consistentRows / rows.Count;
            return ratio >= _options.MinColumnConsistency;
        }

        /// <summary>
        /// Checks minimum column count (minimum 3).
        /// </summary>
        private bool CheckMinimumColumns(List<TableRow> rows)
        {
            // Determine mode (most frequent value) of column count
            int mostCommonColumnCount = rows
                .GroupBy(r => r.Cells.Count)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;

            return mostCommonColumnCount >= _options.MinColumns;
        }

        /// <summary>
        /// Detects list pattern: short first column + long second column.
        /// Examples: numbered lists, headings.
        /// </summary>
        private bool DetectListPattern(List<TableRow> rows)
        {
            // Ignore structures with more than 2 columns
            int mostCommonColumnCount = rows
                .GroupBy(r => r.Cells.Count)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;

            if (mostCommonColumnCount > Thresholds.MAX_COLUMNS_FOR_LIST_PATTERN)
            {
                return false;
            }

            // Analyze length ratio of first and second columns
            int listPatternCount = 0;

            foreach (TableRow row in rows)
            {
                if (row.Cells.Count < Thresholds.MIN_CELLS_FOR_LIST_ANALYSIS)
                {
                    continue;
                }

                string firstCell = row.Cells[0] ?? string.Empty;
                string secondCell = row.Cells[1] ?? string.Empty;

                int firstLen = firstCell.Trim().Length;
                int secondLen = secondCell.Trim().Length;

                // List pattern: first column short (number, letter), second long (text)
                if (secondLen > 0)
                {
                    double ratio = (double)firstLen / secondLen;
                    if (ratio <= _options.MaxListPatternRatio)
                    {
                        listPatternCount++;
                    }
                }
            }

            double listPatternRatio = (double)listPatternCount / rows.Count;
            return listPatternRatio >= _options.MinListPatternThreshold;
        }

        /// <summary>
        /// Checks minimum cell fill ratio (30%+ non-empty).
        /// </summary>
        private bool CheckCellFillRatio(List<TableRow> rows)
        {
            int totalCells = 0;
            int filledCells = 0;

            foreach (TableRow row in rows)
            {
                foreach (string cell in row.Cells)
                {
                    totalCells++;
                    if (!string.IsNullOrWhiteSpace(cell))
                    {
                        filledCells++;
                    }
                }
            }

            if (totalCells == 0)
            {
                return false;
            }

            double fillRatio = (double)filledCells / totalCells;
            return fillRatio >= _options.MinCellFillRatio;
        }

        #endregion

        #region Deep Analysis Stage

        /// <summary>
        /// Calculates "tableness" score (Table Score) from 0.0 to 1.0.
        /// </summary>
        private double CalculateTableScore(List<TableRow> rows)
        {
            double lengthVariety = CalculateLengthVariety(rows);
            double numericRatio = CalculateNumericRatio(rows);
            double structuralComplexity = CalculateStructuralComplexity(rows);
            double distribution = CalculateDistributionScore(rows);

            double totalWeight = _options.LengthVarietyWeight
                + _options.NumericContentWeight
                + _options.StructuralComplexityWeight
                + _options.DistributionWeight;

            double score = ((lengthVariety * _options.LengthVarietyWeight)
                + (numericRatio * _options.NumericContentWeight)
                + (structuralComplexity * _options.StructuralComplexityWeight)
                + (distribution * _options.DistributionWeight)) / totalWeight;

            return score;
        }

        /// <summary>
        /// Length variety in columns (weight 3).
        /// Calculates standard deviation of text lengths in each column.
        /// </summary>
        private double CalculateLengthVariety(List<TableRow> rows)
        {
            int columnCount = GetMostCommonColumnCount(rows);
            if (columnCount == 0)
            {
                return 0.0;
            }

            double totalVariety = 0.0;

            for (int col = 0; col < columnCount; col++)
            {
                List<int> lengths = [];

                foreach (TableRow row in rows)
                {
                    if (col < row.Cells.Count)
                    {
                        string cell = row.Cells[col] ?? string.Empty;
                        lengths.Add(cell.Trim().Length);
                    }
                }

                if (lengths.Count >= Thresholds.MIN_SAMPLE_COUNT_FOR_DEVIATION)
                {
                    double stdDev = CalculateStandardDeviation(lengths);
                    double normalized = Math.Min(1.0, stdDev / _options.LengthStdDevNormalizer);
                    totalVariety += normalized;
                }
            }

            return totalVariety / columnCount;
        }

        /// <summary>
        /// Numeric content (weight 2).
        /// Counts cells where 30%+ characters are digits.
        /// </summary>
        private double CalculateNumericRatio(List<TableRow> rows)
        {
            int totalCells = 0;
            int numericCells = 0;

            foreach (TableRow row in rows)
            {
                foreach (string cell in row.Cells)
                {
                    if (string.IsNullOrWhiteSpace(cell))
                    {
                        continue;
                    }

                    totalCells++;
                    int digitCount = cell.Count(char.IsDigit);
                    double digitRatio = (double)digitCount / cell.Length;

                    if (digitRatio >= _options.MinDigitRatioForNumeric)
                    {
                        numericCells++;
                    }
                }
            }

            return totalCells > 0 ? (double)numericCells / totalCells : 0.0;
        }

        /// <summary>
        /// Structural complexity (weight 2).
        /// Creates "fingerprint" of each row (cell lengths) and calculates pattern variety.
        /// </summary>
        private double CalculateStructuralComplexity(List<TableRow> rows)
        {
            HashSet<string> uniquePatterns = [];

            foreach (TableRow row in rows)
            {
                // Create fingerprint: length categories via hyphen
                List<string> lengthCategories = [];
                foreach (string cell in row.Cells)
                {
                    int len = (cell ?? string.Empty).Trim().Length;
                    // Categorization: empty (0), short (1-LENGTH_SHORT_THRESHOLD), medium (LENGTH_SHORT_THRESHOLD+1 to LENGTH_MEDIUM_THRESHOLD), long (LENGTH_MEDIUM_THRESHOLD+1 and more)
                    string category = len switch
                    {
                        0 => "E",
                        <= Thresholds.LENGTH_SHORT_THRESHOLD => "S",
                        <= Thresholds.LENGTH_MEDIUM_THRESHOLD => "M",
                        _ => "L"
                    };
                    lengthCategories.Add(category);
                }

                string pattern = string.Join("-", lengthCategories);
                _ = uniquePatterns.Add(pattern);
            }

            double ratio = (double)uniquePatterns.Count / rows.Count;
            double normalized = Math.Min(1.0, ratio / _options.PatternRatioNormalizer);
            return normalized;
        }

        /// <summary>
        /// Distribution uniformity (weight 1).
        /// Calculates fill ratio of each column and maximum deviation from average.
        /// </summary>
        private double CalculateDistributionScore(List<TableRow> rows)
        {
            int columnCount = GetMostCommonColumnCount(rows);
            if (columnCount == 0)
            {
                return 0.0;
            }

            List<double> columnFillRatios = [];

            for (int col = 0; col < columnCount; col++)
            {
                int totalCells = 0;
                int filledCells = 0;

                foreach (TableRow row in rows)
                {
                    if (col < row.Cells.Count)
                    {
                        totalCells++;
                        if (!string.IsNullOrWhiteSpace(row.Cells[col]))
                        {
                            filledCells++;
                        }
                    }
                }

                double fillRatio = totalCells > 0 ? (double)filledCells / totalCells : 0.0;
                columnFillRatios.Add(fillRatio);
            }

            if (columnFillRatios.Count == 0)
            {
                return 0.0;
            }

            double average = columnFillRatios.Average();
            double maxDeviation = columnFillRatios.Max(r => Math.Abs(r - average));

            // Normalize: lower deviation gives higher score
            double deviationRatio = average > 0 ? maxDeviation / average : 0.0;
            return Math.Max(0.0, 1.0 - deviationRatio);
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Returns most frequent column count in table.
        /// </summary>
        private static int GetMostCommonColumnCount(List<TableRow> rows)
        {
            return rows.Count == 0
                ? 0
                : rows
                .GroupBy(r => r.Cells.Count)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;
        }

        /// <summary>
        /// Calculates standard deviation for list of numbers.
        /// Uses single-pass algorithm for performance optimization.
        /// </summary>
        private static double CalculateStandardDeviation(List<int> values)
        {
            if (values.Count < Thresholds.MIN_SAMPLE_COUNT_FOR_DEVIATION)
            {
                return 0.0;
            }

            // Single-pass algorithm: calculate sum and sum of squares in one cycle
            double sum = 0;
            double sumOfSquares = 0;
            int count = values.Count;

            foreach (int value in values)
            {
                sum += value;
                sumOfSquares += value * value;
            }

            // Variance = E[X²] - E[X]²
            // where E[X] = sum/count and E[X²] = sumOfSquares/count
            double mean = sum / count;
            double variance = (sumOfSquares / count) - (mean * mean);

            // Handle floating-point rounding errors that might result in slightly negative variance
            variance = Math.Max(0, variance);

            return Math.Sqrt(variance);
        }

        #endregion
    }
}





namespace PdfTableExtractor.Models
{
    /// <summary>
    /// Конфигурация параметров извлечения таблиц из PDF.
    /// </summary>
    public sealed class ExtractionOptions
    {
        /// <summary>
        /// Минимальное количество строк для валидной таблицы.
        /// </summary>
        public int MinTableRows { get; set; } = 3;

        /// <summary>
        /// Минимальное количество колонок для валидной таблицы.
        /// </summary>
        public int MinTableCols { get; set; } = 3;

        /// <summary>
        /// Количество первых страниц для пропуска (обычно это обложка/оглавление).
        /// </summary>
        public int SkipFirstPages { get; set; } = 3;

        /// <summary>
        /// Максимальное количество страниц для обработки в Debug режиме.
        /// </summary>
        public int DebugPageLimit { get; set; } = 50;

        /// <summary>
        /// Максимальный размер файла в мегабайтах.
        /// </summary>
        public int MaxFileSizeMB { get; set; } = 100;

        /// <summary>
        /// Порог консистентности колонок (0.0 - 1.0).
        /// 0.8 означает что 80% строк должны иметь схожее количество колонок.
        /// </summary>
        public double ColumnConsistencyThreshold { get; set; } = 0.8;

        /// <summary>
        /// Максимальная ширина колонки в Excel.
        /// </summary>
        public double MaxExcelColumnWidth { get; set; } = 100;

        /// <summary>
        /// Минимальная ширина колонки в Excel.
        /// </summary>
        public double MinExcelColumnWidth { get; set; } = 5;

        /// <summary>
        /// Максимальное количество строк для AutoFit в Excel.
        /// </summary>
        public int MaxAutoFitRows { get; set; } = 1000;

        /// <summary>
        /// Настройки фильтрации таблиц.
        /// </summary>
        public TableFilterOptions TableFilter { get; set; } = new();

        /// <summary>
        /// Создает конфигурацию по умолчанию.
        /// </summary>
        public static ExtractionOptions Default => new();
    }

    /// <summary>
    /// Настройки двухэтапной фильтрации таблиц (Fast Rejection + Deep Analysis).
    /// </summary>
    public sealed class TableFilterOptions
    {
        // Этап быстрой отсечки
        /// <summary>
        /// Минимальная консистентность колонок (процент строк с одинаковым количеством колонок).
        /// </summary>
        public double MinColumnConsistency { get; set; } = 0.8;

        /// <summary>
        /// Минимальное количество колонок для валидной таблицы (исключает одноколоночные структуры).
        /// </summary>
        public int MinColumns { get; set; } = 3;

        /// <summary>
        /// Минимальный процент заполненных ячеек (непустых).
        /// </summary>
        public double MinCellFillRatio { get; set; } = 0.3;

        /// <summary>
        /// Максимальное соотношение длин первой ко второй колонке для детектирования паттерна списка.
        /// </summary>
        public double MaxListPatternRatio { get; set; } = 0.3;

        /// <summary>
        /// Минимальный процент строк с паттерном списка для отбрасывания.
        /// </summary>
        public double MinListPatternThreshold { get; set; } = 0.7;

        // Этап глубокого анализа
        /// <summary>
        /// Минимальный порог табличности (Table Score) для принятия структуры как таблицы.
        /// </summary>
        public double MinTableScore { get; set; } = 0.4;

        /// <summary>
        /// Вес критерия "разнообразие длин" в расчете Table Score.
        /// </summary>
        public double LengthVarietyWeight { get; set; } = 3.0;

        /// <summary>
        /// Вес критерия "числовое содержимое" в расчете Table Score.
        /// </summary>
        public double NumericContentWeight { get; set; } = 2.0;

        /// <summary>
        /// Вес критерия "структурная сложность" в расчете Table Score.
        /// </summary>
        public double StructuralComplexityWeight { get; set; } = 2.0;

        /// <summary>
        /// Вес критерия "равномерность распределения" в расчете Table Score.
        /// </summary>
        public double DistributionWeight { get; set; } = 1.0;

        /// <summary>
        /// Минимальный процент цифр в ячейке для классификации как числовой.
        /// </summary>
        public double MinDigitRatioForNumeric { get; set; } = 0.3;

        /// <summary>
        /// Делитель для нормализации стандартного отклонения длин.
        /// </summary>
        public double LengthStdDevNormalizer { get; set; } = 20.0;

        /// <summary>
        /// Делитель для нормализации соотношения уникальных паттернов.
        /// </summary>
        public double PatternRatioNormalizer { get; set; } = 0.3;
    }

}
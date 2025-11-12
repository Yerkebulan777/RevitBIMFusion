namespace ApartmentCalculator
{
    /// <summary>
    /// Полный конструктор со всеми параметрами
    /// </summary>
    public sealed class RoomMapItem(string index, string designation, string keyName, double coefficient)
    {
        /// <summary>
        /// Индекс категории помещения (например: "1.1", "1.2", "2.4" и т.д.)
        /// Соответствует ТЭП назначению из проектной документации
        /// </summary>
        public string Index { get; set; } = index;

        /// <summary>
        /// Назначение помещения (например: "Квартира жилое", "Офис", "Техническое помещение")
        /// Описывает функциональное назначение, а не абстрактный тип
        /// </summary>
        public string Designation { get; set; } = designation;

        /// <summary>
        /// Ключевое (стандартизированное) имя помещения для быстрой идентификации
        /// Формат: [Префикс]_[Название] (например: "Жил_Гостиная", "Тех_ИТП")
        /// </summary>
        public string KeyName { get; set; } = keyName;

        /// <summary>
        /// Коэффициент площади для расчета приведенной площади
        /// </summary>
        public double Coefficient { get; set; } = coefficient;

        public override string ToString()
        {
            return $"[{Index}] {Designation}";
        }


    }
}

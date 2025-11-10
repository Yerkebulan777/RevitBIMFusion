namespace ApartmentCalculator
{
    public sealed class RoomMapItem
    {
        /// <summary>
        /// Индекс категории помещения (например: "1.1", "1.2", "2.4" и т.д.)
        /// Соответствует ТЭП назначению из проектной документации
        /// </summary>
        public string Index { get; set; }

        /// <summary>
        /// Назначение помещения (например: "Квартира жилое", "Офис", "Техническое помещение")
        /// Описывает функциональное назначение, а не абстрактный тип
        /// </summary>
        public string Designation { get; set; }

        /// <summary>
        /// Ключевое (стандартизированное) имя помещения для быстрой идентификации
        /// Формат: [Префикс]_[Название] (например: "Жил_Гостиная", "Тех_ИТП")
        /// </summary>
        public string KeyName { get; set; }

        /// <summary>
        /// Коэффициент площади для расчета приведенной площади
        /// Типичные значения: 0 (не учитывается), 0.3 (терраса), 0.5 (лоджия), 1.0 (полная площадь)
        /// </summary>
        public double Coefficient { get; set; }

        ///// <summary>
        ///// Конструктор с базовыми параметрами (для обратной совместимости)
        ///// </summary>
        //public RoomMapItem(string index, string designation)
        //{
        //    SpaceIndex = index;
        //    Designation = designation;
        //    KeyName = string.Empty;
        //    Coefficient = 1.0;
        //}

        /// <summary>
        /// Полный конструктор со всеми параметрами
        /// </summary>
        public RoomMapItem(string index, string designation, string keyName, double coefficient)
        {
            Index = index;
            KeyName = keyName;
            Designation = designation;
            Coefficient = coefficient;
        }



        /// <summary>
        /// Получает назначение в формате "Категория: Назначение"
        /// Например: "1.1: Квартира жилое"
        /// </summary>
        public string GetFullDesignation() => $"{Index}: {Designation}";


        public override string ToString()
        {
            return $"[{Index}] {Designation} | Key: {KeyName} |";
        }



    }
}

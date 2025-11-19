namespace ApartmentCalculator
{
    public sealed class RoomMapItem(string index, string designation, string name, string key, double coefficient)
    {
        /// <summary>
        /// Индекс категории помещения (например: "1.1", "1.2", "2.4" и т.д.)
        /// </summary>
        public string Index { get; set; } = index;

        /// <summary>
        /// Назначение помещения (например: "Квартира жилое", "Офис", "Техническое помещение")
        /// </summary>
        public string Designation { get; set; } = designation;

        /// <summary>
        /// Название помещения
        /// </summary>
        public string FriendlyName { get; set; } = name;

        /// <summary>
        /// Ключевое имя помещения для быстрой идентификации [Префикс]_[Название]
        /// </summary>
        public string KeyName { get; set; } = key;

        /// <summary>
        /// Коэффициент площади для расчета приведенной площади
        /// </summary>
        public double Coefficient { get; set; } = coefficient;

        public override string ToString()
        {
            return $"[{Index}] {FriendlyName}";
        }



    }
}

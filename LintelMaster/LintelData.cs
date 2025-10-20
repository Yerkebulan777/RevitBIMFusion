using Autodesk.Revit.DB;

namespace LintelMaster
{
    /// <summary>
    /// Описывает размеры и экземпляр перемычки.
    /// </summary>
    public record LintelData
    {
        public readonly SizeKey GroupKey;
        public readonly FamilyInstance Instance;

        public LintelData(FamilyInstance lintel, int thick, int width, int height)
        {
            GroupKey = new SizeKey(thick, width, height);
            Instance = lintel;
        }

        /// <summary>
        /// Название группы, к которой относится перемычка.
        /// </summary>
        public SizeKey GroupName { get; set; }

    }
}




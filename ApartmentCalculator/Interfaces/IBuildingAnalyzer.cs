using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator.Interfaces
{
    /// <summary>
    /// Интерфейс для анализатора зданий
    /// </summary>
    public interface IBuildingAnalyzer
    {
        /// <summary>
        /// Анализирует документ Revit и возвращает информацию о помещениях
        /// </summary>
        /// <param name="doc">Документ Revit для анализа</param>
        /// <returns>Список информации о помещениях с номерами квартир</returns>
        List<RoomInfo> Analyze(Document doc);
    }
}
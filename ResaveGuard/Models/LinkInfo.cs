using Autodesk.Revit.DB;

namespace ResaveGuard.Models
{
    /// <summary>
    /// Информация о связи Revit файла
    /// </summary>
    public class LinkInfo
    {
        public ElementId ElementId { get; set; }
        public string Name { get; set; }
        public string? FoundPath { get; set; }
        public bool IsLoaded { get; set; }
    }
}

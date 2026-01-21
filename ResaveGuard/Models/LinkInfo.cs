using Autodesk.Revit.DB;

namespace ResaveGuard.Models
{
    /// <summary>
    /// Информация о связи Revit файла
    /// </summary>
    public class LinkInfo
    {
        public required ElementId ElementId { get; set; }
        public required string Name { get; set; }
        public string? FoundPath { get; set; }
        public bool IsLoaded { get; set; }
    }
}


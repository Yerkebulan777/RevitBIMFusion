using Autodesk.Revit.UI;

namespace DrawingExportModule.Core;

/// <summary>Контракт процессора экспорта.</summary>
public interface IExportProcessor
{
    public ExportType Type { get; }

    public ExportResult Execute(UIDocument uidoc, ExportRequest request);
}

public enum ExportType
{
    Pdf,
    Dwg,
    Nwc,
    /// <summary>Агрегированный Markdown-снимок элементов (категория/тип/параметры).</summary>
    Data,
    /// <summary>Industry Foundation Classes — открытый формат BIM-обмена.</summary>
    Ifc
}

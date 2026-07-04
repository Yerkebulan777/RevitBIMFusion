using Autodesk.Revit.UI;

namespace ExportModule.Core;

/// <summary>Контракт процессора экспорта.</summary>
public interface IExportProcessor
{
    /// <summary>Тип экспорта.</summary>
    public ExportType Type { get; }

    /// <summary>Выполняет экспорт.</summary>
    public ExportResult Execute(UIDocument uidoc, ExportRequest request);

    /// <summary>Проверяет возможность экспорта.</summary>
    public bool CanExport(UIDocument uidoc);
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

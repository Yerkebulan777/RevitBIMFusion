using Autodesk.Revit.UI;

namespace ExportModule.Core;

/// <summary>Контракт процессора экспорта.</summary>
public interface IExportProcessor
{
    /// <summary>Тип экспорта.</summary>
    public ExportType Type { get; }

    /// <summary>Расширение выходного файла.</summary>
    public string FileExtension { get; }

    /// <summary>Название папки для экспорта.</summary>
    public string FolderName { get; }

    /// <summary>Выполняет экспорт.</summary>
    public ExportResult Execute(UIDocument uidoc, ExportRequest request);

    /// <summary>Проверяет возможность экспорта.</summary>
    public bool CanExport(UIDocument uidoc);
}

public enum ExportType
{
    Pdf,
    Dwg,
    Nwc
}

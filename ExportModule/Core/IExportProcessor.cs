using Autodesk.Revit.UI;

namespace ExportModule.Core;

/// <summary>
/// Интерфейс для обработчиков экспорта
/// </summary>
public interface IExportProcessor
{
    /// <summary>
    /// Тип экспорта
    /// </summary>
    public ExportType Type { get; }

    /// <summary>
    /// Расширение выходного файла
    /// </summary>
    public string FileExtension { get; }

    /// <summary>
    /// Название папки для экспорта
    /// </summary>
    public string FolderName { get; }

    /// <summary>
    /// Выполнить экспорт
    /// </summary>
    public ExportResult Execute(UIDocument uidoc, ExportRequest request);

    /// <summary>
    /// Проверить возможность экспорта
    /// </summary>
    public bool CanExport(UIDocument uidoc);
}

public enum ExportType
{
    Pdf,
    Dwg,
    Nwc
}

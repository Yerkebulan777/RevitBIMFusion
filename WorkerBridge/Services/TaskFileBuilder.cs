using ExportModule.Core;
using System.IO;
using System.Xml.Linq;

namespace WorkerBridge.Services;

/// <summary>Собирает временный TaskFile-XML для интерактивного теста команды.
/// Формат соответствует <see cref="WorkerBridge.Core.TaskFileParser"/>: commandText = канонический код
/// (PDF/DWG/NWC/IFC/DATA), filePath = выбранный .rvt, resultFilePath — во временной папке.</summary>
public static class TaskFileBuilder
{
    /// <summary>Создаёт временный task-файл и возвращает путь к нему.</summary>
    public static string Build(string revitFilePath, ExportType exportType)
    {
        string tempDir = Path.GetTempPath();
        string stamp = Guid.NewGuid().ToString("N");

        string taskFilePath = Path.Combine(tempDir, $"RevitBIMFusion_test_{stamp}.xml");
        string resultFilePath = Path.Combine(tempDir, $"RevitBIMFusion_test_{stamp}_result.xml");

        // Канонический commandText контракта (PDF/…); разбор — Enum.TryParse ignoreCase.
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("taskFile",
                new XElement("commandId", "0"),
                new XElement("commandText", exportType.ToString().ToUpperInvariant()),
                new XElement("filePath", revitFilePath),
                new XElement("resultFilePath", resultFilePath)));

        document.Save(taskFilePath);

        return taskFilePath;
    }
}

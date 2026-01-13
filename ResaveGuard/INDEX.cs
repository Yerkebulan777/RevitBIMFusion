/// <summary>
/// ResaveGuard Public API Index
/// 
/// Основные публичные API для работы с Revit связями
/// </summary>

// ServiceProvider - Основные сервисы для работы с документами
// Экспортируем главный менеджер и сопутствующие сервисы
global using ResaveGuard.Services;

// Helpers - Вспомогательные утилиты
// Строки сравнения, работа с файлами и путями
global using ResaveGuard.Helpers;

// Models - Модели данных
// LinkInfo и другие структуры данных
global using ResaveGuard.Models;

// Commands - Внешние команды для Revit
// OptimizedLinkCommand и OptimizedLinkCommandWithLog
global using ResaveGuard.Commands;

/*
 * ОСНОВНОЙ API:
 * ─────────────────────────────────────────────────────────────────────────────
 * 
 * OptimizedRevitFileLinkManager
 *   │ ProcessLinksAndSave(string revitFilePath) : string
 *   │  Основной метод для обработки связей и пересохранения документа
 *   │
 *   └ .ctor(Document document, Action<string>? outputCallback = null)
 *      Конструктор с опциональным логированием
 * 
 * ВСПОМОГАТЕЛЬНЫЕ УТИЛИТЫ:
 * ─────────────────────────────────────────────────────────────────────────────
 * 
 * OptimizedRevitFileHelper (static)
 *   │ FindLinkedFilePath(...) : string?
 *   │  Нечёткий поиск файлов по имени
 *   │
 *   └ ReSaveRevitFile(...) : string
 *      Пересохранение документа
 * 
 * StringSimilarityHelper (static)
 *   │ CalculateSimilarity(...) : double
 *   │ CalculateDistance(...) : double
 *   └ IsSimilarAboveThreshold(...) : bool
 *
 * ПРИМЕРЫ ИСПОЛЬЗОВАНИЯ:
 * ─────────────────────────────────────────────────────────────────────────────
 * 
 * // Базовое использование
 * var manager = new OptimizedRevitFileLinkManager(doc);
 * string result = manager.ProcessLinksAndSave(doc.PathName);
 * 
 * // С логированием
 * var manager = new OptimizedRevitFileLinkManager(doc, msg => Debug.WriteLine(msg));
 * string result = manager.ProcessLinksAndSave(doc.PathName);
 * 
 * // Сравнение строк
 * double similarity = StringSimilarityHelper.CalculateSimilarity("test1", "test2");
 * bool isSimilar = StringSimilarityHelper.IsSimilarAboveThreshold("a", "b", 0.7);
 */

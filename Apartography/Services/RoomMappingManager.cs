using Apartography.Model;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace Apartography.Services
{
    public sealed class RoomMappingManager
    {
        private static Dictionary<string, RoomMapItem>? RoomMappingData;
        private static readonly ConcurrentDictionary<Autodesk.Revit.DB.ElementId, RoomMapItem?> _mappingCache = new();
        private static readonly HashSet<char> Vowels = ['а', 'е', 'ё', 'и', 'о', 'у', 'ы', 'э', 'ю', 'я'];
        private readonly ILogger _logger;

        public RoomMappingManager(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// Загружает маппинги помещений из XML файла
        /// </summary>
        public void LoadMappingsFromXml()
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                try
                {
                    _logger?.LogInformation("Загрузка маппингов помещений из XML");
                    string xmlFilePath = GetXmlMappingPath();

                    if (!File.Exists(xmlFilePath))
                    {
                        throw new FileNotFoundException($"XML файл маппингов не найден: {xmlFilePath}");
                    }

                    XDocument doc = XDocument.Load(xmlFilePath);
                    XElement? root = doc.Root;

                    if (root == null)
                    {
                        throw new InvalidOperationException("XML файл не содержит корневого элемента");
                    }

                    IEnumerable<XElement> categories = root.Elements();

                    RoomMappingData = new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);

                    foreach (XElement? category in categories.Where(e => e.Name.LocalName == "RoomCategory"))
                    {
                        try
                        {
                            string? categoryIndex = category.Attribute("index")?.Value;
                            string? designation = category.Attribute("designation")?.Value;

                            if (string.IsNullOrEmpty(categoryIndex))
                            {
                                _logger?.LogWarning("Отсутствует атрибут index для категории");
                                continue;
                            }

                            if (string.IsNullOrEmpty(designation))
                            {
                                _logger?.LogWarning("Отсутствует атрибут designation для категории {Index}", categoryIndex);
                                continue;
                            }

                            foreach (XElement? roomElement in category.Elements())
                            {
                                try
                                {
                                    string? roomName = roomElement.Attribute("name")?.Value;
                                    string? keyName = roomElement.Attribute("key_name")?.Value;
                                    string? coeffStr = roomElement.Attribute("coefficient")?.Value;

                                    if (string.IsNullOrEmpty(roomName))
                                    {
                                        _logger?.LogDebug("Пропуск элемента без атрибута name");
                                        continue;
                                    }

                                    if (string.IsNullOrEmpty(keyName))
                                    {
                                        _logger?.LogDebug("Пропуск элемента без атрибута key_name");
                                        continue;
                                    }

                                    if (string.IsNullOrEmpty(coeffStr))
                                    {
                                        _logger?.LogDebug("Пропуск элемента без атрибута coefficient");
                                        continue;
                                    }

                                    if (double.TryParse(coeffStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double coefficient))
                                    {
                                        RoomMapItem mapItem = new(categoryIndex!, designation!, roomName!, keyName!, coefficient!);

                                        string normalizedName = roomName!.ToLower();

                                        if (RoomMappingData.ContainsKey(normalizedName))
                                        {
                                            _logger?.LogWarning("Дублирование ключа маппинга: {RoomName}", roomName);
                                            continue;
                                        }

                                        RoomMappingData[normalizedName] = mapItem;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    _logger?.LogWarning(ex, "Ошибка при обработке элемента помещения: {Error}", ex.Message);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger?.LogWarning(ex, "Ошибка при обработке категории: {Error}", ex.Message);
                        }
                    }

                    _logger?.LogInformation("Загружено {MappingCount} маппингов помещений", RoomMappingData?.Count ?? 0);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Критическая ошибка при загрузке XML маппингов");
                    throw new InvalidOperationException($"Ошибка при загрузке XML: {ex.Message}", ex);
                }
            }
            else
            {
                _logger?.LogDebug("Маппинги уже загружены ({HasItems} элементов)", RoomMappingData.Count);
            }
        }

        /// <summary>
        /// Т пытается получить маппинг для помещения
        /// </summary>
        public bool TryGetMapping(Room room, out RoomMapItem? mapping)
        {
            mapping = null;

            if (room == null)
            {
                _logger?.LogWarning("Попытка получения маппинга для null помещения");
                return false;
            }

            try
            {
                // Проверяем кэш сначала
                if (_mappingCache.TryGetValue(room.Id, out RoomMapItem? cachedMapping))
                {
                    mapping = cachedMapping;
                    return cachedMapping != null;
                }

                if (RoomMappingData?.Count > 0)
                {
                    string roomName = room.Name?.Trim() ?? "";

                    if (string.IsNullOrEmpty(roomName))
                    {
                        _mappingCache[room.Id] = null;
                        _logger?.LogWarning("Попытка получения маппинга для помещения с пустым именем");
                        return false;
                    }

                    string shortenedName = TrimTrailingVowels(roomName.ToLower());

                    // Предварительная фильтрация по длине имени для ускорения поиска
                    List<KeyValuePair<string, RoomMapItem>> filteredMappings = RoomMappingData.Where(kvp =>
                        Math.Abs(kvp.Key.Length - shortenedName.Length) <= 3).ToList();

                    foreach (KeyValuePair<string, RoomMapItem> kvp in filteredMappings)
                    {
                        try
                        {
                            string keyNormalized = TrimTrailingVowels(kvp.Key.ToLower());

                            double similarity = StingSimilarityHelper.ComputeSimilarity(shortenedName, keyNormalized);

                            if (keyNormalized.Contains(shortenedName) && similarity > 0)
                            {
                                double bestSimilarity = similarity + 0.3;
                                mapping = kvp.Value;

                                if (bestSimilarity >= 1)
                                {
                                    _logger?.LogDebug("Найден точный маппинг для {RoomName}: {Designation}", roomName, mapping.Designation);
                                    break;
                                }
                            }

                            if (similarity > 0 && (mapping == null || similarity > 0.75))
                            {
                                mapping = kvp.Value;
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger?.LogWarning(ex, "Ошибка при сравнении имен {RoomName} vs {Key}: {Error}", roomName, kvp.Key, ex.Message);
                        }
                    }
                }
                else
                {
                    _logger?.LogWarning("Данные маппингов не загружены");
                }

                // Кэшируем результат
                _mappingCache[room.Id] = mapping;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при получении маппинга для помещения {RoomName}", room.Name ?? "Unknown");
                _mappingCache[room.Id] = null;
            }

            return mapping != null;
        }

        /// <summary>
        /// Очистка кэша маппингов
        /// </summary>
        public void ClearCache()
        {
            try
            {
                RoomMappingData?.Clear();
                RoomMappingData = null;
                _mappingCache.Clear();
                _logger?.LogInformation("Кэш маппингов очищен");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при очистке кэша маппингов");
            }
        }


        #region Private

        private string GetXmlMappingPath()
        {
            try
            {
                string assemblyDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
                string path = Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");

                _logger?.LogDebug("Путь к XML файлу маппингов: {Path}", path);
                return path;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при определении пути к XML файлу");
                throw;
            }
        }

        private string TrimTrailingVowels(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }

                string normalizedString = text.Normalize();
                int remove = 0;
                int characters = 3;
                int idx = normalizedString.Length;

                while (idx > characters && remove < characters)
                {
                    if (Vowels.Contains(normalizedString[idx - 1]))
                    {
                        idx--;
                        remove++;
                        continue;
                    }
                    return normalizedString.Substring(0, idx);
                }

                return normalizedString;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Ошибка при обрезке гласных для текста {Text}: {Error}", text, ex.Message);
                return text ?? "";
            }
        }

        #endregion
    }
}

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Helpers;
using CommonUtils.Logger;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace ApartmentCalculator
{
    public sealed class RoomMappingManager
    {
        private static Dictionary<string, RoomMapItem>? RoomMappingData;
        private static readonly ConcurrentDictionary<Autodesk.Revit.DB.ElementId, RoomMapItem?> _mappingCache = new();
        private static readonly HashSet<char> Vowels = ['а', 'е', 'ё', 'и', 'о', 'у', 'ы', 'э', 'ю', 'я'];
        private static readonly IModuleLogger _logger = LoggerFactory.CreateLogger<RoomMappingManager>();

        /// <summary>
        /// Загружает маппинги помещений из XML файла
        /// </summary>
        public static void LoadMappingsFromXml()
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                try
                {
                    _logger?.Information("Загрузка маппингов помещений из XML");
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
                                _logger?.Warning("Отсутствует атрибут index для категории");
                                continue;
                            }

                            if (string.IsNullOrEmpty(designation))
                            {
                                _logger?.Warning("Отсутствует атрибут designation для категории {Index}", categoryIndex);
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
                                        _logger?.Debug("Пропуск элемента без атрибута name");
                                        continue;
                                    }

                                    if (string.IsNullOrEmpty(keyName))
                                    {
                                        _logger?.Debug("Пропуск элемента {RoomName} без атрибута key_name", roomName);
                                        continue;
                                    }

                                    if (string.IsNullOrEmpty(coeffStr))
                                    {
                                        _logger?.Debug("Пропуск элемента {RoomName} без атрибута coefficient", roomName);
                                        continue;
                                    }

                                    if (double.TryParse(coeffStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double coefficient))
                                    {
                                        RoomMapItem mapItem = new(categoryIndex!, designation!, roomName!, keyName!, coefficient!);
                                        string normalizedKey = roomName!.ToLower();
                                        
                                        if (RoomMappingData.ContainsKey(normalizedKey))
                                        {
                                            _logger?.Warning("Дублирование ключа маппинга: {RoomName}", roomName);
                                            continue;
                                        }
                                        
                                        RoomMappingData[normalizedKey] = mapItem;
                                    }
                                    else
                                    {
                                        _logger?.Warning("Некорректный коэффициент {CoeffStr} для помещения {RoomName}", coeffStr, roomName);
                                    }
                                }
                                catch (Exception ex)
                                {
                                    _logger?.Warning("Ошибка при обработке элемента помещения: {Error}", ex.Message);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger?.Warning("Ошибка при обработке категории: {Error}", ex.Message);
                        }
                    }

                    _logger?.Information("Загружено {MappingCount} маппингов помещений", RoomMappingData?.Count ?? 0);
                }
                catch (Exception ex)
                {
                    _logger?.Error(ex, "Критическая ошибка при загрузке XML маппингов");
                    throw new InvalidOperationException($"Ошибка при загрузке XML: {ex.Message}", ex);
                }
            }
            else
            {
                _logger?.Debug("Маппинги уже загружены ({Count} элементов)", RoomMappingData.Count);
            }
        }

        /// <summary>
        /// Т пытается получить маппинг для помещения
        /// </summary>
        public static bool TryGetMapping(Room room, out RoomMapItem? mapping)
        {
            mapping = null;
            
            try
            {
                if (room == null)
                {
                    _logger?.Warning("Попытка получения маппинга для null помещения");
                    return false;
                }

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
                        _logger?.Warning("Попытка получения маппинга для помещения с пустым именем");
                        return false;
                    }

                    string shortenedName = TrimTrailingVowels(roomName.ToLower());

                    // Предварительная фильтрация по длине имени для ускорения поиска
                    var filteredMappings = RoomMappingData.Where(kvp => 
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
                                    _logger?.Debug("Найден точный маппинг для {RoomName}: {Designation}", roomName, mapping.Designation);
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
                            _logger?.Warning("Ошибка при сравнении имен {RoomName} vs {Key}: {Error}", roomName, kvp.Key, ex.Message);
                        }
                    }
                }
                else
                {
                    _logger?.Warning("Данные маппингов не загружены");
                }

                // Кэшируем результат
                _mappingCache[room.Id] = mapping;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при получении маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                _mappingCache[room.Id] = null;
            }

            return mapping != null;
        }

        /// <summary>
        /// Очистка кэша маппингов
        /// </summary>
        public static void ClearCache()
        {
            try
            {
                RoomMappingData?.Clear();
                RoomMappingData = null;
                _mappingCache.Clear();
                _logger?.Information("Кэш маппингов очищен");
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при очистке кэша маппингов");
            }
        }


        #region Private

        private static string GetXmlMappingPath()
        {
            try
            {
                string assemblyDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");
                
                _logger?.Debug("Путь к XML файлу маппингов: {Path}", path);
                return path;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при определении пути к XML файлу");
                throw;
            }
        }

        private static string TrimTrailingVowels(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text))
                    return text;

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
                _logger?.Warning("Ошибка при обрезке гласных для текста {Text}: {Error}", text, ex.Message);
                return text ?? "";
            }
        }

        #endregion


    }
}

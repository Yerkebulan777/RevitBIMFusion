using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace ApartmentCalculator
{
    public sealed class RoomAssigner
    {
        private static readonly HashSet<char> Vowels = ['а', 'е', 'ё', 'и', 'о', 'у', 'ы', 'э', 'ю', 'я'];
        private static readonly TextInfo textInfo = CultureInfo.CurrentCulture.TextInfo;
        private static Dictionary<string, RoomMapItem>? RoomMappingData;
        
        /// <summary>
        /// Получает путь к XML файлу с маппингами помещений
        /// </summary>
        public static string GetXmlMappingPath()
        {
            string assemblyDirectory = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");
        }

        /// <summary>
        /// Загружает маппинги помещений из XML файла
        /// 
        public static void LoadMappingsFromXml(string xmlFilePath)
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                try
                {
                    XDocument doc = XDocument.Load(xmlFilePath);
                    XElement root = doc.Root!;

                    IEnumerable<XElement> categories = root.Elements()
                        .Where(e => e.Name.LocalName == "Category");

                    RoomMappingData = new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);

                    foreach (XElement? category in categories)
                    {
                        string? index = category.Attribute("index")?.Value;
                        string? designation = category.Attribute("designation")?.Value;

                        if (!string.IsNullOrEmpty(index) && !string.IsNullOrEmpty(designation))
                        {
                            foreach (XElement? roomElement in category.Elements())
                            {
                                string? roomName = roomElement.Attribute("name")?.Value;
                                string? keyName = roomElement.Attribute("key_name")?.Value;
                                string? coeffStr = roomElement.Attribute("coefficient")?.Value;

                                if (string.IsNullOrEmpty(roomName))
                                {
                                    continue;
                                }

                                if (string.IsNullOrEmpty(keyName))
                                {
                                    continue;
                                }

                                if (string.IsNullOrEmpty(coeffStr))
                                {
                                    continue;
                                }

                                if (double.TryParse(coeffStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double coefficient))
                                {
                                    RoomMapItem mapItem = new(index!, designation!, keyName!, coefficient!);
                                    string normalizedName = roomName!.ToLower();
                                    RoomMappingData[normalizedName] = mapItem;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception($"Ошибка при загрузке XML: {ex.Message}", ex);
                }
            }
        }

        /// <summary>
        /// Пытается получить маппинг для помещения
        /// Поиск выполняется в следующем порядке:
        /// </summary>
        public static bool TryGetMapping(Room room, out RoomMapItem mapping)
        {

            if (RoomMappingData?.Count > 0)
            {
                string roomName = room.Name.Trim();

                if (RoomMappingData.TryGetValue(roomName, out mapping))
                {
                    return true;
                }

                string shortenedName = TrimTrailingVowels(roomName.ToLower());

                foreach (KeyValuePair<string, RoomMapItem> kvp in RoomMappingData)
                {
                    string keyNormalized = kvp.Key.ToLower();

                    if (shortenedName.Contains(keyNormalized))
                    {
                        mapping = kvp.Value;
                        return true;
                    }

                    if (keyNormalized.Contains(shortenedName))
                    {
                        mapping = kvp.Value;
                        return true;
                    }
                }
            }

            throw new KeyNotFoundException($"Помещение '{room.Name}' не определено в маппингах");
        }

        /// <summary>
        /// Устанавливает индекс и назначение для помещения в параметры Revit
        /// </summary>
        public static bool SetIndexAndDesignation(Room room, RoomMapItem roomInfo)
        {
            bool designationSet = SetRoomDesignation(room, roomInfo.Designation);
            bool indexSet = SetRoomIndex(room, roomInfo.Index);

            return designationSet && indexSet;
        }

        /// <summary>
        /// Получает данные маппинга по имени помещения
        /// </summary>
        public static RoomMapItem GetData(string roomName)
        {
            string normalizedRoomName = roomName.Trim().ToLower();

            if (RoomMappingData?.Count > 0)
            {
                if (RoomMappingData.TryGetValue(normalizedRoomName, out RoomMapItem mapItem))
                {
                    return mapItem;
                }

                foreach (KeyValuePair<string, RoomMapItem> kvp in RoomMappingData)
                {
                    if (normalizedRoomName.Contains(kvp.Key))
                    {
                        return kvp.Value;
                    }
                    if (kvp.Key.Contains(normalizedRoomName))
                    {
                        return kvp.Value;
                    }
                }
            }

            throw new KeyNotFoundException($"Помещение '{roomName}' не определено в маппингах");
        }

        /// <summary>
        /// Устанавливает индекс помещения в параметр Revit
        /// </summary>
        private static bool SetRoomIndex(Room room, string index)
        {
            Parameter param = room.LookupParameter("BI_индекс_помещения");
            return param != null && !param.IsReadOnly && param.Set(index);
        }

        /// <summary>
        /// Устанавливает назначение помещения в параметр Revit
        /// </summary>
        private static bool SetRoomDesignation(Room room, string designation)
        {
            Parameter param = room.LookupParameter("BI_назначение_помещения");

            if (param == null || param.IsReadOnly)
            {
                param = room.LookupParameter("BI_тип_помещения");
            }

            return param != null && !param.IsReadOnly && param.Set(designation);
        }

        public static void ClearCache()
        {
            RoomMappingData?.Clear();
            RoomMappingData = null;
        }


        private static string TrimTrailingVowels(string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                int remove = 0;
                int characters = 3;
                int idx = value.Length;
                while (idx > characters && remove < characters)
                {
                    if (Vowels.Contains(value[idx]))
                    {
                        idx--;
                        remove++;
                        continue;
                    }
                    return value.Substring(0, idx);
                }
            }

            return value;
        }



    }
}

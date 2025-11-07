using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using System.Xml.Linq;

namespace ApartmentCalculator
{
    public sealed class RoomMapItem(string index, string type)
    {
        public string Index { get; set; } = index;
        public string RoomType { get; set; } = type;
    }


    public sealed class RoomIndexAssigner
    {
        private static Dictionary<string, RoomMapItem>? RoomMappingData;

        public static void LoadMappingsFromXml(string xmlFilePath)
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                try
                {
                    XDocument doc = XDocument.Load(xmlFilePath);
                    IEnumerable<XElement> categories = doc.Root.Elements("Category");
                    RoomMappingData = new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);

                    foreach (XElement? category in categories)
                    {
                        string? type = category.Attribute("type")?.Value;
                        string? index = category.Attribute("index")?.Value;

                        if (!string.IsNullOrEmpty(index) && !string.IsNullOrEmpty(type))
                        {
                            foreach (XElement? room in category.Elements("Room"))
                            {
                                string? roomName = room.Value?.Trim();

                                if (!string.IsNullOrEmpty(roomName))
                                {
                                    RoomMappingData[roomName!.ToLower()] = new RoomMapItem(index!, type!);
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
        /// Получает индекс и тип помещения по имени без записи в Room
        /// </summary>
        public static RoomMapItem? GetRoomMappingByName(string roomName)
        {
            try
            {
                return GetRoomInfoByName(roomName.Trim());
            }
            catch
            {
                return null;
            }
        }

        public static bool SetIndexAndType(Room room, string roomName)
        {
            RoomMapItem? roomInfo = GetRoomInfoByName(roomName.Trim());

            bool indexSet = SetRoomIndex(room, roomInfo.Index);
            bool typeSet = SetRoomType(room, roomInfo.RoomType);

            return roomInfo is not null && indexSet && typeSet;
        }


        private static RoomMapItem GetRoomInfoByName(string roomName)
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                throw new InvalidOperationException("Данные сопоставления помещений не загружены");
            }

            if (RoomMappingData.TryGetValue(roomName, out RoomMapItem? roomInfo))
            {
                return roomInfo;
            }

            foreach (KeyValuePair<string, RoomMapItem> kvp in RoomMappingData)
            {
                if (roomName.Contains(kvp.Key) || kvp.Key.Contains(roomName))
                {
                    return kvp.Value;
                }
            }

            throw new KeyNotFoundException($"Помещение с именем {roomName} не найдено!");
        }

        private static bool SetRoomIndex(Room room, string index)
        {
            Parameter param = room.LookupParameter("BI_индекс_помещения");
            return param != null && !param.IsReadOnly && param.Set(index);
        }

        private static bool SetRoomType(Room room, string type)
        {
            Parameter param = room.LookupParameter("BI_тип_помещения");
            return param != null && !param.IsReadOnly && param.Set(type);
        }

        public static void ClearCache()
        {
            RoomMappingData?.Clear();
            RoomMappingData = null;
        }
    }
}
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using System.IO;
using System.Xml.Linq;

namespace ApartmentCalculator
{
    public sealed class RoomAssigner
    {
        private static Dictionary<string, RoomMapItem>? RoomMappingData;


        public static string GetXmlMappingPath()
        {
            string assemblyDirectory = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");
        }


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
                            foreach (XElement? room in category.Elements("Instance"))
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


        public static bool TryGetMapping(Room room, out RoomMapItem mapping)
        {
            if (room is null)
            {
                mapping = null!;
                return false;
            }

            string normalizedRoomName = room.Name.Trim().ToLower();

            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                mapping = null!;
                return false;
            }

            if (RoomMappingData.TryGetValue(normalizedRoomName, out mapping))
            {
                return true;
            }

            foreach (KeyValuePair<string, RoomMapItem> kvp in RoomMappingData)
            {
                if (normalizedRoomName.Contains(kvp.Key) || kvp.Key.Contains(normalizedRoomName))
                {
                    mapping = kvp.Value;
                    return true;
                }
            }

            mapping = null!;
            return false;
        }


        public static bool SetIndexAndType(Room room, string roomName)
        {
            RoomMapItem? roomInfo = GetData(roomName.Trim());

            bool indexSet = SetRoomIndex(room, roomInfo.Index);
            bool typeSet = SetRoomType(room, roomInfo.RoomType);

            return roomInfo is not null && indexSet && typeSet;
        }


        public static RoomMapItem GetData(string roomName)
        {
            string normalizedRoomName = roomName.Trim();

            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                throw new InvalidOperationException("Данные сопоставления не загружены");
            }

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

            throw new KeyNotFoundException($"Помещение {roomName} не определенно");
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
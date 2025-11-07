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


    public class RoomIndexAssigner
    {
        private static Dictionary<string, RoomMapItem> _roomMapping = [];

        public static void LoadMappingsFromXml(string xmlFilePath)
        {
            try
            {
                XDocument doc = XDocument.Load(xmlFilePath);
                IEnumerable<XElement> categories = doc.Root.Elements("Category");
                _roomMapping = new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);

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
                                _roomMapping[roomName!.ToLower()] = new RoomMapItem(index!, type!);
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



        public static void SetAllRoomParameters(Document doc, List<Room> allRooms, string xmlFilePath)
        {
            if (_roomMapping.Count == 0)
            {
                LoadMappingsFromXml(xmlFilePath);
            }

            using Transaction trans = new(doc, "Установка параметров помещений");

            _ = trans.Start();

            int failedCount = 0;
            int successCount = 0;

            foreach (Room room in allRooms)
            {
                try
                {
                    SetRoomParameters(room);
                    successCount++;
                }
                catch
                {
                    failedCount++;
                }
            }

            _ = trans.Commit();

            _ = System.Windows.MessageBox.Show(
                $"Обработано помещений: {successCount}\nОшибок: {failedCount}",
                "Установка параметров завершена");
        }


        public static void SetRoomParameters(Room room)
        {
            string roomName = room.Name.ToLower().Trim();
            RoomMapItem? roomInfo = GetRoomInfoByName(roomName);

            if (roomInfo != null)
            {
                SetRoomIndex(room, roomInfo.Index);
                SetRoomType(room, roomInfo.RoomType);
            }
        }

        private static void SetRoomIndex(Room room, string index)
        {
            Parameter param = room.LookupParameter("BI_индекс_помещения");
            if (param != null && !param.IsReadOnly)
            {
                _ = param.Set(index);
            }
        }

        private static void SetRoomType(Room room, string type)
        {
            Parameter param = room.LookupParameter("BI_тип_помещения");
            if (param != null && !param.IsReadOnly)
            {
                _ = param.Set(type);
            }
        }

        private static RoomMapItem GetRoomInfoByName(string roomName)
        {
            if (_roomMapping.TryGetValue(roomName, out RoomMapItem? roomInfo))
            {
                return roomInfo;
            }

            foreach (KeyValuePair<string, RoomMapItem> kvp in _roomMapping)
            {
                if (roomName.Contains(kvp.Key) || kvp.Key.Contains(roomName))
                {
                    return kvp.Value;
                }
            }

            throw new KeyNotFoundException($"Помещение с именем {roomName} не найдено!");
        }

        public static void AddRoomMapping(string roomName, string index, string type)
        {
            _roomMapping ??= new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);
            _roomMapping[roomName.ToLower().Trim()] = new RoomMapItem(index, type);
        }

        public static Dictionary<string, RoomMapItem> GetAllMappings()
        {
            return _roomMapping == null
                ? throw new InvalidOperationException("Словарь не загружен")
                : new Dictionary<string, RoomMapItem>(_roomMapping);
        }

        public static void ClearCache()
        {
            _roomMapping.Clear();
        }



    }
}
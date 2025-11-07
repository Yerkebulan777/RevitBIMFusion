using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using System.IO;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    public class ApartmentographyCommand : IExternalCommand
    {
        private static readonly string XmlMappingFilePath = GetXmlMappingPath();

        private static string GetXmlMappingPath()
        {
            string assemblyDirectory = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RoomIndexAssigner.LoadMappingsFromXml(XmlMappingFilePath);

            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            int roundingDigits = 2;

            List<RoomInfo> roomInfos = [];

            ICollection<Element> revitRooms = new FilteredElementCollector(doc).OfClass(typeof(Room)).WherePasses(new RoomFilter()).ToElements();

            // Фаза 1: Сбор данных без транзакций
            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is Room room && room.IsValidObject)
                {
                    if (room.LevelId != ElementId.InvalidElementId)
                    {
                        string roomNameLower = room.Name.ToLower();
                        RoomMapItem? mapping = RoomIndexAssigner.GetRoomMappingByName(roomNameLower);

                        if (mapping != null)
                        {
                            RoomInfo roomInfo = new(room, mapping.Index, mapping.RoomType);
                            roomInfos.Add(roomInfo);
                        }
                    }
                }
            }

            // Фаза 2: Обработка данных (без транзакций)
            ApartmentAreaCalculator calculator = new("BI_индекс_помещения", roundingDigits);
            Dictionary<string, ApartmentInfo> apartments = calculator.ProcessRooms(roomInfos);

            // Фаза 3: Запись всех параметров в одной транзакции
            using (Transaction tx = new(doc, "Установка параметров помещений и квартир"))
            {
                _ = tx.Start();

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Room is Room room)
                        {
                            // Устанавливаем индекс и тип из RoomInfo
                            SetRoomParameter(room, "BI_индекс_помещения", roomInfo.Index);
                            SetRoomParameter(room, "BI_тип_помещения", roomInfo.Type);

                            // Устанавливаем параметры квартиры
                            SetRoomParameter(room, "BI_количество_комнат", apartment.RoomCount);
                            SetRoomParameter(room, "BI_площадь_квартиры_общая", apartment.TotalArea);
                            SetRoomParameter(room, "BI_площадь_квартиры_жилая", apartment.LivingArea);

                            // Устанавливаем параметры помещения
                            SetRoomParameter(room, "BI_площадь_с_коэффициентом", roomInfo.RoomAreaWithCoeff);
                            SetRoomParameter(room, "BI_коэффициент_площади", roomInfo.RoomCoefficient);
                        }
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {roomInfos.Count} помещений.");

            return Result.Succeeded;
        }

        /// <summary>
        /// Устанавливает значение параметра для помещения, с безопасной проверкой как в RoomIndexAssigner.
        /// </summary>
        private void SetRoomParameter(Room room, string paramName, object value)
        {
            Parameter param = room.LookupParameter(paramName);

            if (param == null || param.IsReadOnly)
            {
                return;
            }

            if (value is int intVal)
            {
                _ = param.Set(intVal);
            }
            else if (value is string stringVal)
            {
                _ = param.Set(stringVal);
            }
            else if (value is double doubleVal)
            {
                _ = param.Set(doubleVal);
            }
        }
    }
}

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using System.IO;
using System.Reflection;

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
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            int roundingDigits = 2;

            List<Room> rooms = [];

            RoomIndexAssigner.LoadMappingsFromXml(XmlMappingFilePath);

            ICollection<Element> revitRooms = new FilteredElementCollector(doc).OfClass(typeof(Room)).WherePasses(new RoomFilter()).ToElements();

            using Transaction trans = new(doc, "Установка параметров помещений");

            _ = trans.Start();

            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is Room room && room.IsValidObject)
                {
                    if (room.LevelId != ElementId.InvalidElementId)
                    {
                        string roomNameLower = room.Name.ToLower();

                        if (RoomIndexAssigner.SetIndexAndType(room, roomNameLower))
                        {
                            rooms.Add(room);
                        }

                    }
                }
            }

            _ = trans.Commit();

            ApartmentAreaCalculator calculator = new("BI_индекс_помещения", roundingDigits);
            Dictionary<string, ApartmentInfo> apartments = calculator.ProcessRooms(rooms);

            using (Transaction tx = new(doc, "Renovate apartment space"))
            {
                _ = tx.Start();

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Room is Room room)
                        {
                            SetRoomParameter(room, "BI_количество_комнат", apartment.RoomCount);
                            SetRoomParameter(room, "BI_площадь_квартиры_общая", apartment.TotalArea);
                            SetRoomParameter(room, "BI_площадь_квартиры_жилая", apartment.LivingArea);
                            SetRoomParameter(room, "BI_площадь_с_коэффициентом", roomInfo.RoomAreaWithCoeff);
                            SetRoomParameter(room, "BI_коэффициент_площади", roomInfo.RoomCoefficient);
                        }
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {rooms.Count} помещений.");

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

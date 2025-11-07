using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    public class ApartmentographyCommand : IExternalCommand
    {
        private static readonly string XmlMappingFilePath = RoomAssigner.GetXmlMappingPath();

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RoomAssigner.LoadMappingsFromXml(XmlMappingFilePath);
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            int roundingDigits = 2;

            List<RoomInfo> roomInfos = [];

            ICollection<Element> revitRooms = new FilteredElementCollector(doc).OfClass(typeof(Room)).WherePasses(new RoomFilter()).ToElements();

            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is Room room && room.IsValidObject)
                {
                    if (room.LevelId != ElementId.InvalidElementId)
                    {
                        RoomMapItem? mapping = RoomAssigner.GetData(room.Name.ToLower());

                        if (mapping is null)
                        {
                            message = $"Помещение '{room.Name}' не определенно!";
                            uidoc.Selection.SetElementIds([room.Id]);
                            return Result.Failed;
                        }

                        RoomInfo roomInfo = new(room, mapping.Index, mapping.RoomType);
                        roomInfos.Add(roomInfo);
                    }
                }
            }

            ApartmentAreaCalculator calculator = new("BI_тип_помещения", roundingDigits);
            Dictionary<string, ApartmentInfo> apartments = calculator.ProcessRooms(roomInfos);

            using (Transaction tx = new(doc, "Установка параметров помещений и квартир"))
            {
                _ = tx.Start();

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Instance is Room room)
                        {
                            SetRoomParameter(room, "BI_количество_комнат", apartment.RoomCount);
                            SetRoomParameter(room, "BI_площадь_квартиры_общая", apartment.TotalArea);
                            SetRoomParameter(room, "BI_площадь_квартиры_жилая", apartment.LivingArea);
                            SetRoomParameter(room, "BI_площадь_с_коэффициентом", roomInfo.RoomAreaWithCoeff);
                            SetRoomParameter(room, "BI_коэффициент_площади", roomInfo.RoomCoefficient);
                            SetRoomParameter(room, "BI_индекс_помещения", roomInfo.Index);
                            SetRoomParameter(room, "BI_тип_помещения", roomInfo.RoomType);
                        }
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {roomInfos.Count} помещений!");

            return Result.Succeeded;
        }


        private void SetRoomParameter(Room room, string paramName, object? value)
        {
            Parameter param = room.LookupParameter(paramName);

            if (param != null && !param.IsReadOnly)
            {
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
}

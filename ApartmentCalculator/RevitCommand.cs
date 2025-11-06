using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    public class RevitCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            ICollection<Element> revitRooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().ToElements();

            List<Room> rooms = [];

            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is Room room && room.LevelId != ElementId.InvalidElementId)
                {
                    rooms.Add(room);
                }
            }

            // Установка точности округления (можно сделать настраиваемой)
            int rounding = 2;

            // Выполнение расчетов
            ApartmentAreaCalculator calculator = new(rounding);
            List<RoomInfo> processedRooms = calculator.ProcessRooms(rooms, rounding);

            // Обновление параметров помещений в Revit
            using (Transaction tx = new(doc, "Обновить площади квартир"))
            {
                _ = tx.Start();

                foreach (RoomInfo roomInfo in processedRooms)
                {
                    if (roomInfo.Room is Room room)
                    {
                        SetRoomParameter(room, "BI_ApartmentRoomCount", roomInfo.ApartmentRoomCount);
                        SetRoomParameter(room, "BI_ApartmentTotalAreaWithCoeff", roomInfo.ApartmentAreaWithCoeff);
                        SetRoomParameter(room, "BI_ApartmentLivingArea", roomInfo.ApartmentLivingArea);
                        SetRoomParameter(room, "BI_ApartmentTotalArea", roomInfo.ApartmentTotalArea);
                        SetRoomParameter(room, "BI_RoomCoefficient", roomInfo.RoomCoefficient);
                        SetRoomParameter(room, "BI_RoomAreaWithCoeff", roomInfo.RoomAreaWithCoeff);
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {processedRooms.Count} помещений.");

            return Result.Succeeded;
        }

        /// <summary>
        /// Устанавливает значение параметра для помещения.
        /// </summary>
        private void SetRoomParameter(Autodesk.Revit.DB.Architecture.Room room, string paramName, object value)
        {
            Parameter param = room.LookupParameter(paramName);
            if (param != null && !param.IsReadOnly)
            {
                if (value is double)
                {
                    _ = param.Set((double)value);
                }
                else if (value is int)
                {
                    _ = param.Set((int)value);
                }
                else if (value is string)
                {
                    _ = param.Set((string)value);
                }
            }
        }
    }
}

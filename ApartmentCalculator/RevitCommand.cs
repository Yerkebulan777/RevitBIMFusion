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
            Dictionary<string, ApartmentInfo> apartments = calculator.ProcessRooms(rooms);

            // Обновление параметров помещений в Revit
            using (Transaction tx = new(doc, "Обновить площади квартир"))
            {
                _ = tx.Start();

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Room is Room room)
                        {
                            // Параметры квартиры
                            SetRoomParameter(room, "BI_ApartmentRoomCount", apartment.RoomCount);
                            SetRoomParameter(room, "BI_ApartmentTotalAreaWithCoeff", apartment.TotalAreaWithCoeff);
                            SetRoomParameter(room, "BI_ApartmentLivingArea", apartment.LivingArea);
                            SetRoomParameter(room, "BI_ApartmentTotalArea", apartment.TotalArea);

                            // Параметры помещения
                            SetRoomParameter(room, "BI_RoomCoefficient", roomInfo.RoomCoefficient);
                            SetRoomParameter(room, "BI_RoomAreaWithCoeff", roomInfo.RoomAreaWithCoeff);
                        }
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {rooms.Count} помещений.");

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

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using System.Diagnostics;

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

                //"BI_номер_квартиры";
                //"BI_индекс_помещения";
                //"BI_площадь_квартиры";

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Room is Room room)
                        {
                            SetRoomParameter(room, "BI_количество_комнат", apartment.RoomCount);
                            SetRoomParameter(room, "BI_площадь_квартиры_общая", apartment.TotalArea);
                            SetRoomParameter(room, "BI_площадь_квартиры_жилая", apartment.LivingArea);
                            SetRoomParameter(room, "BI_площадь_с_коэффициентом", apartment.TotalAreaWithCoeff);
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
        /// Устанавливает значение параметра для помещения.
        /// </summary>
        private void SetRoomParameter(Room room, string paramName, object value)
        {
            Parameter param = room.LookupParameter(paramName);

            if (param is null)
            {
                throw new InvalidOperationException($"Не найден параметр: {paramName} ({room.Id})");
            }
            else if (param.IsReadOnly)
            {
                throw new InvalidOperationException($"{paramName} параметр только для чтения ({room.Id})");
            }
            else if (value is int intVal)
            {
                Debug.Assert(param.Set(intVal), "Не установлено значение");
            }
            else if (value is string stringVal)
            {
                Debug.Assert(param.Set(stringVal), "Не установлено значение");
            }
            else if (value is double doubleVal)
            {
                Debug.Assert(param.Set(doubleVal), "Не установлено значение");
            }
        }




    }
}

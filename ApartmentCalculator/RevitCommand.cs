using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace ApartmentCalculator
{
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.Manual)]
    public class RevitCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Получение всех помещений из модели Revit
            FilteredElementCollector collector = new(doc);
            ICollection<Element> revitRooms = collector.OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().ToElements();

            if (revitRooms.Count == 0)
            {
                message = "В проекте не найдены помещения.";
                return Result.Failed;
            }

            // 2. Извлечение необходимых данных из помещений
            List<dynamic> roomsForCalculator = [];
            List<string> roomNumbers = [];
            List<int> roomTypes = []; // Предполагаем, что тип комнаты - это целочисленный параметр

            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is not Autodesk.Revit.DB.Architecture.Room room)
                {
                    continue;
                }

                roomsForCalculator.Add(room); // ApartmentAreaCalculator ожидает List<dynamic>
                roomNumbers.Add(room.Number);

                // Для roomTypes, предполагаем наличие параметра "Тип помещения" (целочисленного)
                // Если такого параметра нет, будет использовано значение по умолчанию 0.
                // Замените "Тип помещения" на имя вашего реального параметра.
                Parameter roomTypeParam = room.LookupParameter("Тип помещения");
                roomTypes.Add(roomTypeParam != null && roomTypeParam.HasValue ? roomTypeParam.AsInteger() : 0);
            }

            // 3. Установка точности округления (можно сделать настраиваемой)
            int roundingPrecision = 2;

            // 4. Выполнение расчетов
            ApartmentAreaCalculator calculator = new(roundingPrecision);
            List<RoomInfo> processedRooms = calculator.ProcessRooms(roomsForCalculator, roomNumbers, roomTypes, roundingPrecision);

            // 5. Обновление параметров помещений в Revit
            using (Transaction tx = new(doc, "Обновить площади квартир"))
            {
                _ = tx.Start();

                foreach (RoomInfo roomInfo in processedRooms)
                {
                    if (roomInfo.Room is not Autodesk.Revit.DB.Architecture.Room room)
                    {
                        continue;
                    }

                    // Обновляем параметры для каждого помещения.
                    // Убедитесь, что эти параметры существуют в вашем проекте Revit.
                    SetRoomParameter(room, "BI_ApartmentRoomCount", roomInfo.ApartmentRoomCount);
                    SetRoomParameter(room, "BI_ApartmentTotalAreaWithCoeff", roomInfo.ApartmentTotalAreaWithCoeff);
                    SetRoomParameter(room, "BI_ApartmentLivingArea", roomInfo.ApartmentLivingArea);
                    SetRoomParameter(room, "BI_ApartmentTotalArea", roomInfo.ApartmentTotalArea);
                    SetRoomParameter(room, "BI_RoomCoefficient", roomInfo.RoomCoefficient);
                    SetRoomParameter(room, "BI_RoomAreaWithCoeff", roomInfo.RoomAreaWithCoeff);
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

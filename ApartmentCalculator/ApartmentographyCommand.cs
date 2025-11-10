using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;
using System.Diagnostics;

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
            List<RoomInfo> roomInfos = [];
            int roundingDigits = 3;

            ICollection<Element> revitRooms = new FilteredElementCollector(doc).WherePasses(new RoomFilter()).ToElements();

            foreach (Element roomElem in revitRooms)
            {
                if (roomElem is Room room && room.IsValidObject)
                {
                    if (room.LevelId != ElementId.InvalidElementId)
                    {
                        if (!RoomAssigner.TryGetMapping(room, out RoomMapItem mapping))
                        {
                            message = $"Помещение {room.Name} не определенно!";
                            uidoc.Selection.SetElementIds([room.Id]);
                            uidoc.ShowElements(room);
                            return Result.Failed;
                        }

                        RoomInfo roomInfo = new(room, mapping.Index, mapping.Designation);
                        roomInfos.Add(roomInfo);
                    }
                }
            }

            ApartmentAreaCalculator calculator = new(roundingDigits);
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
                            ParameterHelper.SetParameterValue(room, "Назначение", roomInfo.RoomType, StorageType.String);
                            ParameterHelper.SetParameterValue(room, "BI_тип_помещения", roomInfo.RoomType, StorageType.String);
                            ParameterHelper.SetParameterValue(room, "BI_количество_комнат", apartment.RoomCount, StorageType.Integer);
                            ParameterHelper.SetParameterValue(room, "BI_площадь_квартиры_общая", apartment.TotalArea, StorageType.Double);
                            ParameterHelper.SetParameterValue(room, "BI_площадь_квартиры_жилая", apartment.LivingArea, StorageType.Double);
                            ParameterHelper.SetParameterValue(room, "BI_площадь_с_коэффициентом", roomInfo.RoomAreaWithCoeff, StorageType.Double);
                            ParameterHelper.SetParameterValue(room, "BI_коэффициент_площади", roomInfo.RoomCoefficient, StorageType.Double);
                            //SetParameterValue(room, "BI_индекс_помещения", roomInfo.RoomCoefficient, StorageType.Double);
                            //SetParameterValue(room, "BI_квартира", roomInfo.RoomCoefficient, StorageType.Double);
                        }
                    }
                }

                _ = tx.Commit();
            }

            _ = TaskDialog.Show("Готово", $"Расчеты выполнены для {roomInfos.Count} помещений!");

            return Result.Succeeded;
        }




    }
}

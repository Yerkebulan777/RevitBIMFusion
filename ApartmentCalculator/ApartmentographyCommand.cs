using ApartmentCalculator.Model;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using CommonUtils.Logger;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    [Transaction(TransactionMode.Manual)]
    public class ApartmentographyCommand : IExternalCommand
    {
        // Правило задания параметра «BI_квартира»:
        //1. Нумерация квартир начинается с входной группы со двора слева направо по часовой стрелке(на первых жилых этажах).
        //2. Нумерация квартир продолжается с лестницы слева направо по часовой стрелке(как правило на типовых этажах).
        //3. Нумерация сквозная начинается с первого подъезда по порядку.
        //4. Нумерация офисов проводится с лицевого фасада (не со двора) слева направо начиная с последнего подъезда по порядку.

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            IModuleLogger logger = LoggerFactory.CreateLogger<ApartmentographyCommand>();
            UIDocument uidoc = commandData.Application.ActiveUIDocument;

            WallAnalyzer wallAnalyzer = new();
            wallAnalyzer.FindExteriorWallsByRayTracing(uidoc);
            RoomMappingManager.LoadMappingsFromXml();
            Document doc = uidoc.Document;

            int roundingDigits = 3;

            BuildingAnalyzer analyzer = new(logger);
            List<RoomInfo> roomInfos = analyzer.Analyze(doc);
            ApartmentAreaCalculator calculator = new(roundingDigits);
            Dictionary<string, ApartmentInfo> apartments = calculator.ProcessRooms(roomInfos);

            using (Transaction tx = new(doc, "Установка параметров помещений"))
            {
                _ = tx.Start();

                foreach (ApartmentInfo apartment in apartments.Values)
                {
                    foreach (RoomInfo roomInfo in apartment.ApartmentRooms)
                    {
                        if (roomInfo.Instance is Room room)
                        {
                            ParameterHelper.SetParameterValue(room, "Назначение", roomInfo.Designation, StorageType.String);
                            ParameterHelper.SetParameterValue(room, "BI_тип_помещения", roomInfo.Designation, StorageType.String);
                            ParameterHelper.SetParameterValue(room, "BI_индекс_помещения", roomInfo.SpaceIndex, StorageType.Double);

                            if (Math.Round(roomInfo.SpaceIndex) == 1)
                            {
                                ParameterHelper.SetParameterValue(room, "BI_квартира", apartment.ApartmentNumberInt, StorageType.Double);
                                ParameterHelper.SetParameterValue(room, "BI_количество_комнат", apartment.RoomCount, StorageType.Integer);
                                ParameterHelper.SetParameterValue(room, "BI_площадь_квартиры_общая", apartment.TotalArea, StorageType.Double);
                                ParameterHelper.SetParameterValue(room, "BI_площадь_квартиры_жилая", apartment.LivingArea, StorageType.Double);
                                ParameterHelper.SetParameterValue(room, "BI_коэффициент_площади", roomInfo.RoomCoefficient, StorageType.Double);
                                ParameterHelper.SetParameterValue(room, "BI_площадь_с_коэффициентом", roomInfo.RoomAreaWithCoeff, StorageType.Double);
                            }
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

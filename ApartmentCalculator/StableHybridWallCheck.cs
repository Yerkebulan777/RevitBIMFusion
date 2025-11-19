using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

namespace ApartmentCalculator
{
    public class StableHybridWallCheck
    {
        public void RunHybridWallCheck(UIDocument uidoc)
        {
            Document doc = uidoc.Document;

            // Используем HashSet для хранения ID стен, чтобы избежать дубликатов
            HashSet<ElementId> exteriorWallIds = [];

            // Нам нужны настройки для получения границ
            SpatialElementBoundaryOptions boundaryOptions = new()
            {
                SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.CoreCenter
            };

            // 1. Собираем все Помещения (Rooms) в модели
            // Мы должны делать это по фазам, но для примера возьмем все "новые"
            FilteredElementCollector roomCollector = new FilteredElementCollector(doc)
                .OfClass(typeof(SpatialElement))
                .WherePasses(new RoomFilter())
                .WhereElementIsNotElementType();

            foreach (SpatialElement spatialElement in roomCollector.Cast<SpatialElement>())
            {
                if (spatialElement.IsValidObject)
                {
                    // Получаем сегменты границ для каждого помещения
                    IList<IList<BoundarySegment>> boundarySegments = spatialElement.GetBoundarySegments(boundaryOptions);

                    foreach (IList<BoundarySegment> segmentList in boundarySegments)
                    {
                        foreach (BoundarySegment segment in segmentList)
                        {
                            // 2. --- Вот "Гибридный алгоритм" (Истинный) ---
                            // Проверяем, примыкает ли этот сегмент к другому помещению.
                            // Если LinkElementId недействителен, значит, с другой стороны - "улица"
                            // Это и есть наша "геометрическая" проверка.
                            if (segment.LinkElementId == ElementId.InvalidElementId)
                            {
                                // 3. Получаем ID самой стены
                                ElementId wallId = segment.ElementId;
                                if (wallId != ElementId.InvalidElementId)
                                {
                                    // Проверяем, действительно ли это стена (а не, например, Curtain Wall)
                                    Element elem = doc.GetElement(wallId);
                                    if (elem is Wall)
                                    {
                                        _ = exteriorWallIds.Add(wallId);
                                    }
                                }
                            }
                        }
                    }
                }
            }


            // Выделяем найденные стены в интерфейсе Revit
            uidoc.Selection.SetElementIds([.. exteriorWallIds]);

            TaskDialog.Show("Готово", $"Найдено и выделено {exteriorWallIds.Count} наружных стен (по геометрии помещений).");

        }
    }
}
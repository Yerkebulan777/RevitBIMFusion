using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils;
using RevitUtils.Helpers;
using System.Text;

namespace LevelAssignment
{
    public sealed class AssignmentProcessor(Document document, ILogger logger)
    {
        private readonly Document _document = EnsureNotNull(document, nameof(document));
        private readonly ILogger _logger = EnsureNotNull(logger, nameof(logger));
        private readonly FloorInfoGenerator _floorInfoGenerator = new(logger);

        private static T EnsureNotNull<T>(T value, string name) where T : class
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(value, name);
            return value;
        }
        private readonly BoundaryCalculator _boundaryCalculator = new(logger);

        private ElementMulticategoryFilter ModelCategoryFilter { get; set; } = default!;
        private SharedParameterElement LevelSharedParameter { get; set; } = default!;
        private List<FloorData> FloorDataCollection { get; set; } = new();
        private Outline ProjectBoundaryOutline { get; set; } = default!;

        /// <summary>
        /// Выполняет полный цикл анализа и назначения элементов к этажам
        /// </summary>
        public string Execute(Guid sharedParameterGuid)
        {
            StringBuilder output = new();

            double offset = UnitManager.MmToFoot(300);
            double сlearance = UnitManager.MmToFoot(100);

            _ = output.AppendLine("=== ASSIGNMENT OF ELEMENTS TO FLOORS ===");

            LevelSharedParameter = SharedParameterElement.Lookup(_document, sharedParameterGuid);

            if (LevelSharedParameter is null)
            {
                _logger.LogWarning("Shared parameter {ParameterGuid} not found", sharedParameterGuid);
                throw new InvalidOperationException($"Shared parameter {sharedParameterGuid} not found");
            }

            FloorDataCollection = _floorInfoGenerator.GenerateFloorModels(_document);

            ProjectBoundaryOutline = _boundaryCalculator.ComputeProjectBoundary(_document, FloorDataCollection);

            (List<ElementId> modelCategoryIds, _) = CategoryHelper.GetModelCategoryIds(_document);

            ModelCategoryFilter = new ElementMulticategoryFilter(modelCategoryIds);

            _ = output.AppendLine($"Shared parameter: {LevelSharedParameter?.Name}");
            _ = output.AppendLine($"Number of floors: {FloorDataCollection?.Count}");
            _ = output.AppendLine("Start process:");

            ICollection<ElementId> elementIds = new List<ElementId>();

            foreach (FloorData floor in FloorDataCollection)
            {
                try
                {
                    _ = output.AppendLine();

                    floor.AggregateLevelFilter();
                    floor.ModelCategoryFilter = ModelCategoryFilter;
                    floor.LevelSharedParameter = LevelSharedParameter;
                    floor.CreateIntersectFilter(ProjectBoundaryOutline, offset, сlearance);

                    elementIds = floor.CreateLevelCollector(_document).ToElementIds();

                    foreach (Element element in floor.CreateExcludedCollector(_document, elementIds))
                    {
                        if (element is FamilyInstance instance)
                        {
                            Element parent = FamilyHelper.GetParentFamily(instance);

                            if (parent is null && floor.IsContained(in element))
                            {
                                elementIds.Add(element.Id);
                            }
                            else if (parent is not null && floor.IsContained(in parent))
                            {
                                elementIds.Add(parent.Id);
                            }
                        }
                        else if (floor.IsContained(in element))
                        {
                            elementIds.Add(element.Id);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _ = output.AppendLine($"Error during floor processing: {ex.Message}");
                }
                finally
                {
                    _ = output.AppendLine();
                    _ = output.AppendLine($"✅ Floor: {floor.DisplayName} <<{floor.FloorIndex}>> ");
                    _ = output.AppendLine($"✅ Floor height: {UnitManager.FootToMt(floor.Height)} м.");
                    _ = output.AppendLine($"✅ Floor elevat: {UnitManager.FootToMt(floor.ProjectElevation)} м.");
                    _ = output.AppendLine(SetParameterValue(_document, elementIds, floor.FloorIndex));
                }
            }

            _ = output.AppendLine("Level assignment execution completed");

            return output.ToString();
        }

        /// <summary>
        /// Устанавливает значение параметра для элементов
        /// </summary>
        public string SetParameterValue(Document doc, ICollection<ElementId> elementIds, int value)
        {
            int assignedCount = 0;
            StringBuilder output = new();

            _ = output.AppendLine($"Start setting value to {value}");

            InternalDefinition paramDefinition = LevelSharedParameter.GetDefinition();

            TransactionHelper.CreateTransaction(doc, $"SetFloorNumber", () =>
            {
                foreach (ElementId elementId in elementIds)
                {
                    Element element = doc.GetElement(elementId);

                    Parameter param = element?.get_Parameter(paramDefinition);

                    if (param is not null && !param.IsReadOnly)
                    {
                        if (param.UserModifiable && param.Set(value))
                        {
                            assignedCount++;
                            continue;
                        }

                        _ = output.AppendLine($"❌ {element.Id}");
                    }
                }
            });

            _ = output.AppendLine($"Total elements assigned: {assignedCount}");

            return output.ToString();
        }
    }
}

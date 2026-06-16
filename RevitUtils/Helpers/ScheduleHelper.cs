using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers
{
    public static class ScheduleHelper
    {
        public static ViewSchedule CreateSchedule(Document doc, string name, ElementId categoryId, ILogger? logger = null)
        {
            ViewSchedule? schedule = null;

            using (Transaction t = new(doc, "Создание спецификации"))
            {
                _ = t.Start();

                try
                {
                    // Проверяем, не занято ли имя
                    if (IsScheduleNameUnique(doc, name))
                    {
                        schedule = ViewSchedule.CreateSchedule(doc, categoryId);
                        schedule.Name = name;
                    }
                    else
                    {
                        // Если имя занято, можно добавить суффикс или вернуть null
                        throw new ArgumentException($"Спецификация с именем '{name}' уже существует.");
                    }

                    _ = t.Commit();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to create schedule '{ScheduleName}'", name);
                    _ = t.RollBack();
                    throw;
                }
            }

            return schedule;
        }

        /// <summary>
        /// Добавляет поле в спецификацию по встроенному параметру (BuiltInParameter).
        /// </summary>
        public static ScheduleField? AddField(Document doc, ViewSchedule schedule, BuiltInParameter bip)
        {
            ElementId paramId = new(bip);
            return AddField(doc, schedule, paramId);
        }

        /// <summary>
        /// Добавляет поле в спецификацию по ID параметра или находит его по имени среди доступных полей.
        /// </summary>
        public static ScheduleField? AddField(Document doc, ViewSchedule schedule, ElementId paramId)
        {
            ScheduleDefinition definition = schedule.Definition;

            // Ищем SchedulableField, который соответствует нужному параметру
            SchedulableField? schedulableField = definition.GetSchedulableFields().FirstOrDefault(sf => sf.ParameterId == paramId);

            return schedulableField != null ? definition.AddField(schedulableField) : null;
        }

        /// <summary>
        /// Добавляет поле по имени (полезно для общих параметров или параметров проекта).
        /// </summary>
        public static ScheduleField? AddFieldByName(Document doc, ViewSchedule schedule, string paramName)
        {
            ScheduleDefinition definition = schedule.Definition;

            // Перебор всех доступных полей для данной категории
            foreach (SchedulableField sf in definition.GetSchedulableFields())
            {
                if (sf.GetName(doc).Equals(paramName, StringComparison.InvariantCultureIgnoreCase))
                {
                    return definition.AddField(sf);
                }
            }

            return null;
        }

        /// <summary>
        /// Добавляет фильтр в спецификацию.
        /// </summary>
        /// <param name="schedule">Спецификация</param>
        /// <param name="fieldId">ID поля спецификации (ScheduleField.FieldId)</param>
        /// <param name="filterType">Тип фильтра (равно, больше, содержит...)</param>
        /// <param name="value">Значение (double, int, string или ElementId)</param>
        public static void AddFilter(ViewSchedule schedule, ScheduleFieldId fieldId, ScheduleFilterType filterType, object value)
        {
            ScheduleDefinition definition = schedule.Definition;
            ScheduleFilter? filter = null;

            if (value is double dVal)
            {
                filter = new ScheduleFilter(fieldId, filterType, dVal);
            }
            else if (value is int iVal)
            {
                filter = new ScheduleFilter(fieldId, filterType, iVal);
            }
            else if (value is string sVal)
            {
                filter = new ScheduleFilter(fieldId, filterType, sVal);
            }
            else if (value is ElementId idVal)
            {
                filter = new ScheduleFilter(fieldId, filterType, idVal);
            }

            if (filter != null)
            {
                definition.AddFilter(filter);
            }
        }

        /// <summary>
        /// Настраивает сортировку/группирование.
        /// </summary>
        public static void AddSorting(ViewSchedule schedule, ScheduleFieldId fieldId, bool ascending = true, bool header = false, bool footer = false, bool blankLine = false)
        {
            ScheduleDefinition definition = schedule.Definition;
            ScheduleSortGroupField sortField = new(fieldId)
            {
                SortOrder = ascending ? ScheduleSortOrder.Ascending : ScheduleSortOrder.Descending,

                ShowHeader = header,
                ShowFooter = footer,
                ShowBlankLine = blankLine
            };

            definition.AddSortGroupField(sortField);
        }

        /// <summary>
        /// Скрывает поле (например, если оно нужно только для фильтрации).
        /// </summary>
        public static void HideField(ViewSchedule schedule, ScheduleField field)
        {
            field.IsHidden = true;
        }

        /// <summary>
        /// Устанавливает галочку "Для каждого экземпляра" (Itemize every instance).
        /// </summary>
        public static void SetItemizeEveryInstance(ViewSchedule schedule, bool enable)
        {
            schedule.Definition.IsItemized = enable;
        }

        private static bool IsScheduleNameUnique(Document doc, string name)
        {
            return !new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .Any(v => v.Name.Equals(name, StringComparison.InvariantCultureIgnoreCase));
        }
    }
}